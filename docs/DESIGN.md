# FFXIVSpanish Patcher — diseño técnico

Documento de arquitectura vigente a partir de v0.6.0. Para instrucciones operativas de agentes,
consultar `../AGENTS.md`; para la política de desfase de versiones, `COMPATIBILITY.md`.

## Propósito

Aplicación de escritorio self-contained que lee únicamente las páginas EXD necesarias de una
instalación local de Final Fantasy XIV, aplica traducciones al castellano y genera un `.pmp`
instalable con Penumbra.

La aplicación no modifica la instalación ni distribuye datos del juego. La GUI es un shell fino:
todo el procesamiento vive en el pipeline y en las bibliotecas propias bajo `vendor/`.

Desde v0.6.0 el mismo pipeline tiene un segundo anfitrión: un plugin de Dalamud que genera el mismo
mod dentro del juego y lo instala directamente en Penumbra, sin pasar por un `.pmp`. Se describe en
[Plugin de Dalamud](#plugin-de-dalamud).

## Decisiones cerradas

| Área | Decisión |
| --- | --- |
| GUI | .NET 10, Avalonia UI y MVVM |
| Paridad | Una sola vista XAML y el mismo diseño en Windows, Linux y macOS |
| Distribución | Self-contained y single-file por RID; Nexus reutiliza el mismo ZIP de GitHub para Linux y macOS (Windows solo en GitHub) |
| Traducciones | Blob Zstandard (huellas de la fuente + JSONL) embebido en el ejecutable single-file |
| Datos FFXIV | Extracción lean desde la instalación del usuario |
| Integridad | Obligatoria; no existe opción para desactivarla |
| Version mismatch | Confirmación explícita y *best effort* auditable |
| Categorías | Metadatos curados, contadores/enablement derivados del corpus |
| Tests EXD | Fixtures sintéticos generados en código |
| Markdown | Markdig validado y controles Avalonia nativos; sin WebView |
| Plugin | Dalamud API 15; reutiliza el pipeline, no duplica parcheo ni verificación |
| Penumbra desde el plugin | Contratos IPC v5 por nombre; sin dependencia binaria de `Penumbra.Api` |
| Alcance del plugin | Solo la colección Base/Default; nunca borra el mod |
| Versionado | Patcher, plugin y corpus comparten versión: un tag, una release |
| Texturas | Opcionales y apagadas por defecto; no van embebidas: se descargan a una caché local desde un repositorio de datos propio |

## Layout

```text
src/
  FFXIVSpanishPatcher.App/
    Services/                       shell, actualizaciones, Dalamud, Markdown
    ViewModels/                     estado MVVM, consola y etapas
    Views/                          MainWindow, renderer Markdown, consola seleccionable
  FFXIVSpanishPatcher.Pipeline/     load → resolve → patch → package → verify; caché y descarga de texturas
  FFXIVSpanishPatcher.Plugin/       plugin de Dalamud: sesión, ventana ImGui, IPC e instalador
vendor/
  XivSpanish.Core/                  modelos y manifest
  XivSpanish.GameData/              Lumina, EXH/EXD, SeString y patcher binario
  XivSpanish.Packaging/             broadcast, alias, guards y gates
data/
  translations.dat                 corpus runtime versionado
  recommended-game-version.txt     referencia exacta de FFXIV
  translation-milestones.md        historial mostrado por la GUI
tests/
  FFXIVSpanishPatcher.Tests/        unitarias e integración EXD sintética
  FFXIVSpanishPatcher.App.Tests/    ViewModel, servicios y Avalonia headless
  FFXIVSpanishPatcher.Plugin.Tests/ estado, IPC con fakes, instalador y paquete del plugin
tools/
  XivSpanish.BlobBuilder/           sync/build del blob
  XivSpanish.TextureBuilder/        .psd → .tex BC7 + manifiesto (herramienta del mantenedor)
dalamud/
  pluginmaster.json                repositorio de Dalamud; lo escribe la release
```

`vendor/` se sembró desde `FFXIV-Spanish`, pero ahora es código propio de este repositorio. No debe
sobrescribirse mediante una resincronización masiva; las mejoras se portan manualmente y se prueban.

## Pipeline

### Abstracciones

```text
ITranslationSource      carga corpus embebido o fixtures
IPatchBackend           resuelve sheets/rows y expone IBaseExdSource
IPatchBackendFactory    abre cliente real o backend sintético
ModTreeVerifier          valida árbol Penumbra v4 antes de archivarlo
IIntegrityVerifier       reabre ZIP y valida estructura y contenido
PatchPipeline           orquesta y emite PipelineEvent
```

### Flujo

```mermaid
flowchart LR
  A["Cargar corpus"] --> B["Generar todas categorías"]
  B --> D["Resolver hojas, filas y páginas"]
  D --> C["Leer EXD y pasar el SeString gate"]
  C --> E["Aplicar replacements"]
  E --> F["Guard de contaminación"]
  F --> G["Escribir árbol v4 temporal"]
  G --> H["Verificar árbol"]
  H --> I["Comprimir y verificar ZIP"]
  I --> J["Promover atómicamente"]
```

`IPatchBackend.ResolveExd` devuelve `Resolved`, `MissingSheet` o `UnresolvedRow`. El pipeline sigue
con las páginas válidas, emite sus avisos y devuelve estadísticas estructuradas.

### Paquete Penumbra v4 y categorías

El `.pmp` contiene siempre todas las páginas EXD que se hayan podido parchear. `meta.json` usa
`FileVersion: 4`, sin `default_mod.json` ni `group_*.json`, y define un único grupo Multi estable:
`Categorías de traducción`. Sus diez opciones agrupan los redirects por dominio. La selección de
Avalonia solo calcula `DefaultSettings`, es decir, qué casillas aparecen activadas al importar en
Penumbra; no excluye datos del paquete.

Cada payload se escribe bajo `files/categories/{orden}-{dominio}/exd/...`. Antes de crear el ZIP,
`ModTreeVerifier` reabre `meta.json` y todos los archivos del árbol: exige v4, grupo/opciones/orden
estables, bitfield válido, redirects seguros y únicos, payload existente sin symlinks u huérfanos y
cabecera `EXDF`. `IntegrityVerifier` repite la comprobación relevante tras reabrir el ZIP. Cualquier
fallo conserva la salida anterior.

### Contrato binario SeString

Las longitudes de cuerpos macro y runs usan enteros compactos del cliente:

- Los bytes de tipo `0x01..0xCF` son enteros inline. Como almacenan `longitud + 1`, `0xCF`
  representa la longitud inline máxima: 206 bytes.
- `0xD0..0xEF` son tipos de expresión, no longitudes. Nunca deben emitirse como prefijo.
- Desde 207 bytes se usa la forma extendida `0xF0..0xFE`; por ejemplo, 207 se codifica `F0 CF`.

`SeStringTree` recalcula de dentro hacia fuera todos los prefijos afectados. No se acortan
traducciones para evitar esta frontera. Las pruebas deben fijar bytes esperados en 206/207 y cubrir
un EXD sintético completo: validar solo encode y decode con el mismo codec puede ocultar un error
autoconsistente que el cliente interpretaría como una expresión.

### Texturas

Las texturas traducidas (rótulos y logos con texto) son opcionales. No viajan en el ejecutable ni
en la DLL: se publican en el repositorio de datos `FFXIV-Spanish-Textures` y cada anfitrión las
baja a una caché local.

```text
FFXIV-Spanish  data/textures/psd/<ruta del juego>.psd
  → TextureBuilder export   lee el composite, toma dimensiones de la textura original del juego,
                            codifica BC7 con mipmaps, deriva la gemela de baja resolución
  → FFXIV-Spanish-Textures  manifest.json + tex/<ruta del juego>.zst (zstd por fichero)
                            + dict/<nombre>.zst (diccionario compartido por estilo)
  → TextureDownloader       solo lo que falta o ha cambiado; reanudable
  → TextureCache            carpeta local con su índice
  → PatchPipeline           copia las texturas al árbol v4
```

`manifest.json` (esquema 2) lista por textura su ruta de juego, SHA-256 y tamaño del fichero
comprimido, el SHA-256 de la textura original contra la que se hizo y, si lo usa, el nombre de su
diccionario. Un esquema más nuevo que el
conocido se rechaza entero. `TextureDownloader` compara el manifiesto con la caché, descarga en
paralelo (8 a la vez en el patcher, 4 en el plugin) verificando cada hash, y borra de la caché lo
que ya no se publica.

Un diccionario son unas decenas de texturas ya publicadas de un mismo estilo, concatenadas. El
resto del grupo se comprime contra él: cada textura sigue siendo un fichero, la descarga por
diferencias no cambia y el lote ocupa en torno a un 24 % menos (medido: 52,4 → 39,8 MiB con 682
ficheros, diccionario incluido). `dictionaries.json`, en el repositorio de datos, dice qué prefijos
de ruta comparten diccionario; el exportador lo construye la primera vez a partir de lo publicado y
**no lo vuelve a generar nunca**. Lo que el juego añada o cambie después no lo invalida: una
textura rehecha se recomprime contra el mismo diccionario, un estilo nuevo recibe otro con otro
nombre y una textura suelta se publica sin ninguno. El cliente baja primero los diccionarios que
le faltan, los verifica igual que una textura y borra los que nada en la caché usa ya. La ventana
de compresión es de 32 MiB (`TextureCodec.WindowLog`), así que un diccionario no pasa de 24 MiB.

`PatchRequest.TextureCachePath` activa la inclusión. Por cada textura cacheada, el pipeline lee la
original del juego con `IPatchBackend.ReadGameFile` y compara su hash con el del manifiesto: si un
parche de FFXIV la ha cambiado, la textura se omite con un aviso en vez de sustituir una imagen que
ya no es la misma. Las aceptadas se escriben bajo `files/textures/<ruta del juego>` y `meta.json`
gana un segundo grupo Multi, `Texturas`, con una sola opción, `Texturas traducidas`. Sin texturas
ese grupo no existe. `ModTreeVerifier` acepta uno o dos grupos y exige que el segundo sea
exactamente ese.

La baja coincidencia solo puede ignorarse si la GUI ha comparado dos versiones conocidas y el
usuario ha confirmado `BestEffortVersionMismatch`. En modo estricto, el guard conserva su función de
detectar una base contaminada o incompatible.

### Salidas

- `Ok`: `.pmp` verificado, sin omisiones.
- `PackagedWithMisses`: `.pmp` verificado y utilizable, con cobertura parcial.
- `NothingToPackage`: ninguna escritura; no se publica paquete vacío.
- `Contaminated`: guard estricto.
- `ValidationFailed`: el temporal no pasó integridad.
- `GameDataError`: no se pudo abrir o leer la instalación.
- `OutputError`: fallo al escribir o promover.

El resultado incluye `PatchStatistics`; la GUI no reconstruye métricas analizando texto.

### Transacción de salida

Cada ejecución usa un staging con GUID y un temporal hermano de la salida. El verificador se ejecuta
siempre sobre ese temporal. Solo un paquete válido reemplaza de forma atómica el destino; cualquier
fallo conserva la salida anterior. Staging y temporales se limpian en `finally`.

## GUI

`MainWindow.axaml` es común a todos los RIDs. Tamaño por defecto `1280 × 875`, mínimo
`1200 × 680` para caber en un portátil de `1366 × 768` y en 1080p con escala del 125-150 %. Al
abrirse, la ventana se ajusta al área de trabajo de la pantalla. Tema oscuro azul noche. Las superficies usan degradados lineales y radiales nativos de
Avalonia: no hay HTML, WebView ni una implementación visual distinta por plataforma.

La tipografía de interfaz es Inter, suministrada por `Avalonia.Fonts.Inter`. Los titulares
editoriales usan Noto Serif embebida bajo SIL OFL 1.1. De este modo la métrica, el peso y el
interlineado son reproducibles en Windows, Linux y macOS aunque el sistema no tenga esas fuentes.

La vista contiene:

- cabecera con logo centrado, «Edición Dawntrail» e indicadores `Preparación → Generando → Resultado`;
- comprobaciones de juego, versión, corpus y Penumbra;
- categorías avanzadas en cinco columnas y dos filas;
- casilla «Incluir texturas traducidas», marcada como novedad, y botón para vaciar la caché, visible
  solo cuando hay algo descargado;
- aviso persistente y modal para version mismatch;
- hito «Empieza Dawntrail», con un icono por expansión de ARR a Dawntrail, e historial Markdown;
- estado listo/progreso/resultado;
- consola grande de ancho completo;
- pie con salida, corpus y estado.

Reglas de ergonomía que la vista mantiene:

- ningún texto informativo baja de 10,5 px;
- una comprobación solo muestra ✓ cuando es cierta: ruta inválida, versión sin leer y corpus cargando
  tienen su propio icono, y «FFXIV compatible» solo aparece si las versiones coinciden;
- una baldosa que hace algo lo dice en cian (`Cambiar ruta…`, `Clic para revisar`); la de Penumbra
  solo es pulsable mientras hay algo que revisar;
- el progreso indica `Paso N de 5` y el resultado, el siguiente paso;
- `Esc` cierra hitos y modales sin aceptarlos, y al abrirse reciben el foco en la opción que no
  cambia nada;
- durante la generación no se puede cambiar la ruta del juego, las categorías ni la casilla de
  texturas;
- marcar la casilla de texturas no descarga nada: la descarga es el primer paso de «Crear
  traducción». Si las texturas pedidas no se consiguen todas, la generación falla en vez de
  publicar un mod sin ellas.

Los indicadores de etapa no son botones. No hay cancelación porque el proceso es corto. No hay toggle
de integridad. Cero categorías deshabilita la acción principal.

### Consola

`ConsoleLogTextBlock` deriva de `AvaloniaEdit.TextEditor` en modo solo lectura. El documento rope
conserva el historial completo, pero el editor crea líneas visuales únicamente para el viewport.
Un `DocumentColorizingTransformer` aplica los colores de hora, componente y nivel al construir cada
línea visible. Así se mantienen selección continua, `Ctrl+A`, `Ctrl+C` y scroll fluido sin crear
miles de controles ni un árbol de `Run` completo.

Los eventos se acumulan en el dispatcher y cada lote se inserta como un único bloque de texto. El
append conserva la selección y solo hace autoscroll si el usuario estaba abajo y no ha desplazado la
vista desde que se programó. Ese seguimiento mueve únicamente el eje vertical, conserva la posición
horizontal y no permite desplazarse bajo el final del documento. El pipeline sigue emitiendo una
línea de resultado por cada página y todos los avisos normales; `--debug` añade trazas internas de
broadcast y `miss`.

### Markdown

`TranslationMilestoneService` parsea `data/translation-milestones.md` con Markdig, valida una lista
cerrada de nodos y rechaza HTML, imágenes y enlaces no HTTP(S). `MarkdownAvaloniaRenderer` crea
controles nativos para conservar el diseño y evitar una superficie web.

### Dalamud/Penumbra

`DalamudPenumbraService` inspecciona raíces conocidas de XIVLauncher, XLCore y XIV on Mac. Solo
considera Penumbra presente si encuentra un manifiesto identificable. Si
`IsResumeGameAfterPluginLoad` no es `true`, la GUI ofrece corregirlo.

El botón **Pásate al plugin de Dalamud** añade el repositorio personalizado del plugin a
`ThirdRepoList`, tras una confirmación que explica el cambio. Respeta el formato de Dalamud
(Newtonsoft con `$type` como primera propiedad), reactiva la entrada si ya existía desactivada y no
toca una lista con una forma desconocida. No necesita Penumbra: basta con que exista la configuración
de Dalamud.

El botón solo se muestra mientras la invitación se puede cumplir (`CanInstallPlugin`): hay
configuración de Dalamud, se puede abrir en escritura exclusiva, el juego está cerrado, el
repositorio no está añadido y el plugin no está instalado. Se evalúa al arrancar y al pulsar; no se
vuelve a evaluar si el juego se cierra con el patcher abierto.

Después instala el plugin. Dalamud no tiene cola de instalación: al arrancar carga lo que haya en
`installedPlugins/<InternalName>/<versión>/` y activa en el perfil por defecto un plugin que ningún
perfil conoce. `GitHubPluginPackageSource` lee `dalamud/pluginmaster.json`, solo sigue un
`DownloadLinkInstall` que apunte a las releases del propio repositorio y descarga el ZIP con límite
de tamaño. `DalamudPenumbraService.InstallPlugin` lo extrae en un directorio temporal junto a
`installedPlugins`, rechaza entradas que escapen de él, exige el DLL y un manifiesto con el
`InternalName` esperado y una versión válida, anota `InstalledFromUrl` y `WorkingPluginId` como hace
el instalador de Dalamud y lo mueve a su sitio. Nunca sustituye un plugin ya instalado: actualizarlo
es cosa de Dalamud. Es la segunda conexión de red del patcher, junto a la comprobación de versión, y
solo ocurre tras la confirmación. La descarga va antes de tocar Dalamud: si falla, no se cambia nada
y el botón sigue disponible. El repositorio se compara por URL exacta, igual que hace Dalamud al
emparejar un plugin con su repositorio; reutilizar una entrada con otra grafía dejaría el plugin
huérfano y sin cargar. Esta ruta depende del comportamiento interno de Dalamud, no de un contrato público:
revisarla si una versión nueva deja de cargar el plugin.

Las dos ediciones de la configuración se hacen con temporal en el mismo directorio, flush, detección SHA-256 de cambios
concurrentes, reemplazo atómico y relectura, y nunca con el juego abierto. Todo fallo de esta
integración externa es silencioso por contrato.

Los destellos del botón y de la barra de progreso animan un pincel de gradiente. El pincel en reposo
del control animado debe ser también un gradiente: con un color sólido, Avalonia lanza una excepción
al arrancar o parar la animación.

## Plugin de Dalamud

`FFXIVSpanishPatcher.Plugin` es un segundo anfitrión del pipeline. No contiene lógica de parcheo,
SeString ni verificación: construye un `PatchRequest`, obtiene un árbol v4 verificado y se ocupa de
lo que el patcher deja al usuario, es decir, instalarlo, activarlo y mantenerlo.

### Componentes

```text
Plugin                          punto de entrada; conecta servicios, comando y ventana
TranslationManagerSession       orquestación: carga, reconciliación, regeneración, eventos
TranslationManagerWindow        ventana ImGui; solo dibuja y pide acciones a la sesión
TranslationManagerNotifications avisos de Dalamud (carga temprana, reinicio, versión nueva)
TranslationManagerController    máquina de estados y exclusión mutua de operaciones
PipelineTreeBuilder             ejecuta el pipeline y devuelve un árbol v4 verificado
DalamudPatchBackend             IPatchBackend sobre IDataManager.GameData
PenumbraIpcClient               wrappers tipados de la API IPC v5 y disponibilidad
PenumbraModIdentityService      localiza y adopta el mod existente
ModInstaller                    promoción transaccional con copia de seguridad y rollback
CategorySyncService             categorías y activación en Base/Default, en ambos sentidos
RegenerationPlanner             decide si hay que regenerar a partir del fingerprint
PluginTextureService            caché de texturas, consulta del manifiesto y descarga
PluginUpdateCheck               compara la versión instalada con la publicada en el repositorio
```

Las reglas que no dependen de Dalamud (estado de cabecera, activación, reinicio pendiente, modelo
de la ventana) son clases puras con tests propios.

### Datos del juego

El plugin no abre la instalación por su cuenta: lee EXH y EXD a través del `GameData` que ya
mantiene Dalamud, sin poseerlo ni liberarlo. El corpus, la versión recomendada y los hitos van
embebidos en la DLL.

### Hilos

Descompresión del corpus, lectura EXD, parcheo, hash, escritura y verificación se ejecutan fuera
del hilo del juego. Las llamadas IPC a Penumbra se serializan en el hilo de framework, salvo
durante la carga de arranque, en la que Dalamud aún retiene el juego. La primera lectura de la
biblioteca de mods también se hace fuera de ese hilo.

### Penumbra

El plugin consume la API pública IPC de Penumbra por nombre y firma. Exige versión breaking `5` y
feature `15` o superior; con cualquier otra cosa carga en modo degradado y explica qué falta. Se
suscribe a la inicialización, descarga y cambios de directorio de Penumbra para reconectar sin
recargar.

Identidad del mod, compartida con el patcher:

- directorio canónico `FFXIVSpanish`, nombre `FFXIV en Español`;
- marcador `ffxivspanish.identity.json` dentro del árbol y tag `ffxiv-spanish-managed`;
- los paquetes v0.5 sin marcador se reconocen por la firma estructural exacta de su árbol;
- v0.4 y anteriores no se adoptan.

### Instalación

El candidato y el staging del pipeline se generan dentro del propio directorio de mods, en
carpetas con prefijo de punto (`.FFXIVSpanish.ffxivspanish-candidate-*` y
`.ffxivspanish-pipeline-staging`; el punto no las oculta en Windows) que el plugin nunca registra
en Penumbra y que la siguiente regeneración limpia, en lo posible, si quedaran. Así `ModInstaller`
lleva el candidato a su staging con un renombrado en vez de copiar miles de archivos; solo si están
en volúmenes distintos lo copia. En ambos casos vuelve a verificar el árbol, aparta el árbol
anterior como copia de seguridad, promueve el nuevo por movimiento y avisa a Penumbra (`AddMod` o
`ReloadMod`). El árbol anterior solo se limpia tras el éxito; ante cualquier fallo se restaura.
Nunca se llama a `DeleteMod` y descargar el plugin no borra nada.

Deuda conocida: no hay recuperación automática tras un cierre brusco del proceso entre apartar el
árbol anterior y completar la promoción.

### Categorías y activación

Solo se administra la colección Base/Default, que es la que Penumbra usa para resolver EXD. El
estado se lee siempre de Penumbra; el plugin escribe con `TrySetModSettings` y reconcilia después.
Un cambio hecho en Penumbra (`ModSettingChanged`) se adopta y se persiste, de modo que ambos lados
muestran lo mismo. Un ajuste heredado no se convierte en propio sin confirmación.

Si el mod instalado tiene el grupo `Texturas`, su opción se ofrece como una casilla más junto a las
categorías y sigue las mismas reglas. Si no lo tiene, la casilla no se dibuja.

### Cuándo se regenera

`BuildFingerprint` guarda las entradas de la última instalación correcta: versión del plugin,
SHA-256 del corpus, versión de FFXIV recomendada e instalada, esquema de categorías, formato del
paquete e identidad del mod. Al cargar se compara con las entradas actuales:

- iguales: no se hace ningún trabajo;
- distintas y regeneración automática activa: se regenera durante `LoadAsync`, antes de que Dalamud
  deje continuar al juego;
- distintas y automática desactivada: se avisa y se espera al usuario.

Cambiar categorías no altera el fingerprint. Una regeneración cancelada o fallida pausa la
automática hasta que el usuario actúe.

El fingerprint incluye también `TextureSetId`, que identifica el conjunto de texturas que debe
llevar el mod (vacío si la opción está apagada). Una diferencia **solo** en ese campo arranca una
regeneración automática únicamente si la automática está activada y esas texturas ya estaban en la
caché al cargar el plugin. En cualquier otro caso el planificador devuelve `TexturesPending`: con la
automática activada, las texturas publicadas que falten se descargan una vez por sesión en segundo
plano, sin regenerar, y la siguiente carga las aplica; así el juego en marcha nunca se regenera ni
pide reinicio sin que el usuario lo provoque. Al marcar la casilla, el
plugin lee el manifiesto para mostrar cuántas texturas y megabytes faltan. La descarga es también el primer paso de la
regeneración, salvo en la de la carga temprana, que retiene el arranque del juego y usa lo que ya
haya en la caché. Si la descarga queda incompleta, el plugin regenera con lo que tiene y lo avisa.

Si la versión instalada de FFXIV difiere de la recomendada, el plugin aplica *best effort* sin
pedir confirmación y lo refleja en el estado. Los fallos estructurales y de verificación siguen
siendo fatales.

### Carga temprana y reinicio

El manifiesto declara `LoadSync` y `LoadRequiredState: 2`. Con el ajuste de Dalamud
`IsResumeGameAfterPluginLoad` activo, el juego no continúa hasta que Penumbra y el plugin terminan.
Sin él, el plugin no instala ni edita: ofrece activarlo y exige reiniciar.

El juego solo lee los EXD al arrancar, así que cualquier cambio efectivo (archivos regenerados,
activación o categorías distintas de las del arranque) deja el estado en *reinicio necesario*.
Ese estado se guarda en memoria del proceso del juego, no del plugin: recargar el plugin ni inventa
un reinicio pendiente ni olvida uno real.

### Aviso de versión nueva

Dalamud no indica a un plugin si tiene una actualización pendiente, y el usuario puede tener las
actualizaciones desactivadas o ignorarlas. Un plugin antiguo sigue funcionando, pero instala
traducciones antiguas. Por eso, una vez por carga, el plugin descarga el mismo
`dalamud/pluginmaster.json` del que Dalamud lo instala y compara su `AssemblyVersion` con la del
ensamblado en ejecución.

- La consulta corre en paralelo a la carga y nunca la bloquea: Dalamud retiene el juego hasta que
  `LoadAsync` termina.
- Solo avisa de una versión estrictamente mayor; no ofrece retroceder tras un rollback.
- Cualquier fallo de red o de formato se ignora en silencio.
- No se hace en compilaciones de desarrollo: plugin cargado como dev plugin o versión `0.0.0`.
- Es la única conexión de red del plugin y no envía ningún dato del usuario.

El resultado se muestra como notificación en el primer tick de framework, cuando el juego ya
dibuja, y como aviso fijo en la ventana.

### Empaquetado y distribución

DalamudPackager genera el manifiesto desde el `.csproj` y un ZIP con los archivos de primer nivel
de la salida, sin los ensamblados que aporta Dalamud (`Dalamud`, `Lumina`, `Lumina.Excel`). La
release adjunta ese ZIP y después escribe `dalamud/pluginmaster.json` en la rama principal,
apuntando al asset versionado.

## Datos

`translations.dat` contiene las filas empaquetables (`approved`/`gold`, target no vacío y source key
útil) y unas pocas filas de guarda: filas no aprobadas, sin target, cuyo texto sí está aprobado en
otra columna de su hoja. Impiden que el pipeline rellene esa columna con la traducción de la otra
(`MKDSupportJob.NameEnglish` sigue en inglés aunque `Name` esté traducido). `recommended-game-version.txt` y `translation-milestones.md` se embeben como recursos.

El blob no lleva el texto inglés de cada fila, sino su huella: los primeros 48 bits del SHA-256 del
texto (`SourceFingerprint`). El texto ya está en el juego del usuario, así que el patcher lo lee de
la columna, calcula su huella y solo escribe la traducción cuando coincide con la de la fila. La
comparación es siempre de la columna entera, nunca de una parte. De esa huella dependen:

- la verificación de cada fila: si un parche cambió el texto, la fila se queda en inglés;
- la localización de la columna cuando la etiqueta de campo del corpus no coincide con la del
  juego (por ejemplo `Quest`, `CustomTalk` o `Snipe`);
- el broadcast a filas duplicadas que el corpus no lista, con un catálogo por hoja, campo y huella;
- el guard de contaminación, que cuenta las fuentes que no aparecen.

El broadcast de un texto con macros es más estricto: solo copia una traducción a una fila con
exactamente los mismos bytes que una fila traducida de forma explícita, en el mismo campo. Cada
página usa primero sus propias filas. Si no tiene gemela traducida, consulta las firmas de las
demás páginas de su hoja (`PayloadSignatureCatalog`), que una pasada previa recoge con la misma
comprobación SeString que usa la página, antes de parchear ninguna. Una firma traducida de dos
formas en páginas distintas no se copia a otras páginas; dentro de su página manda la gemela propia.

Sin el texto, el blob pasa de 29,9 a 19,5 MiB. La huella no baja de 48 bits porque el broadcast
compara cientos de millones de pares por generación: con 32 saldría una traducción equivocada cada
pocos builds. El gate SeString necesita el texto fuente, así que corre mientras se parchea cada
página, sobre las filas cuyo texto se encontró.

Dentro del blob, las huellas van juntas antes de las líneas JSON (`TranslationBlob`): son bytes
aleatorios y mezcladas con el texto costarían más al compresor de lo que pesan.

```text
FFXIV-Spanish JSONL
  → BlobBuilder sync (corpus crudo local, git-ignored)
  → BlobBuilder build
  → translations.dat + recommended-game-version.txt
  → recurso de la aplicación
```

Las texturas siguen otro camino: no son un recurso embebido. Su fuente (`.psd`) vive en
`FFXIV-Spanish` y su forma publicada, en `FFXIV-Spanish-Textures`; ver
[Texturas](#texturas). La caché está en `TextureCache` dentro de la carpeta de datos locales de la
aplicación (patcher) o de la carpeta de configuración del plugin.

CI no reconstruye el corpus. Consume exactamente el blob versionado.

## Build y dependencias

El SDK está fijado por `global.json`. No se versionan `packages.lock.json`; CI y release usan restore
normal, que resuelve las dependencias transitivas según las versiones declaradas en los proyectos.
El grafo común declara `win-x64`, `linux-x64` y `osx-arm64` para toda la matriz de publicación.

La publicación usa trimming completo y rootea `Lumina`/`Lumina.Excel`, porque se consulta metadata
generada mediante reflexión. Cambiar dependencias o roots exige ejecutar los binarios publicados.

El plugin usa `Dalamud.NET.Sdk` y compila contra los ensamblados de Dalamud que encuentra en
`DALAMUD_HOME` o en la instalación local de XIVLauncher. Son solo referencia de compilación y nunca
se redistribuyen. CI los descarga de la distribución oficial fijada a un commit concreto y comprueba
el hash del zip antes de abrirlo, porque los tests del plugin cargan ese `Dalamud.dll`. Un paso
aparte compara el pin con lo publicado: avisa si va por detrás y falla si cambia el nivel de API.

`Lumina` y `Lumina.Excel` siguen a ese Dalamud, no a NuGet. El ZIP del plugin no los lleva y en el
juego se ejecuta contra la copia de Dalamud, así que compilar contra una versión más nueva dejaría
pasar una API que esa copia no tiene. `PluginPackageTests` falla si la versión compilada supera la
de Dalamud.

La release solo da permiso de escritura a los dos jobs que no compilan: el que adjunta los assets,
todos a la vez cuando el resto ha terminado, y el que publica `dalamud/pluginmaster.json`. Antes
comprueba que el tag apunta a un commit de la rama principal y pasa la suite completa.

RIDs de release:

- `win-x64`: self-contained single-file con `translations.dat` Zstandard embebido.
- `linux-x64`: self-contained single-file.
- `osx-arm64`: bundle `.app`, icono y firma ad-hoc.

## Estrategia de pruebas

- pipeline y outcomes con backend en memoria;
- EXD sintético para parcheo, broadcast, aliases e integridad;
- hojas/páginas ausentes, `misses`, mismatch y cero aplicadas;
- promoción transaccional y preservación de salida;
- detector de juego/versiones;
- Dalamud/Penumbra y JSON concurrente/incorrecto;
- Markdown válido e inseguro;
- consola con 10.000 líneas y selección;
- smoke headless de la ventana real;
- native publish smoke para los tres RIDs;
- plugin: máquina de estados, fingerprint, contratos IPC de Penumbra con fakes, instalador sobre
  filesystem sintético con fallos inyectados, sincronización de categorías y contenido del ZIP;
- texturas: `.psd` y `.tex` sintéticos generados en código, manifiesto, caché y descarga contra un
  servidor HTTP falso, con cortes, hashes erróneos y reanudación.

No se aceptan fixtures reales de FFXIV.

## Riesgos residuales

1. CI no sustituye una prueba manual con instalación real y Penumbra.
2. Un paquete parcial puede traducir menos contenido; la interfaz debe mantener visibles los avisos.
3. Los cambios de estructura EXD pueden requerir soporte nuevo aunque el *best effort* conserve el
   resto.
4. macOS usa firma ad-hoc, no notarización pública.
5. Las herramientas de terceros pueden mover sus rutas/configuración; esa integración debe seguir
   siendo acotada y silenciosa ante fallos.
6. El plugin depende de la API IPC de Penumbra y del nivel de API de Dalamud. Un cambio incompatible
   en cualquiera de los dos lo deja en modo degradado hasta publicar una versión nueva.
7. La ventana del plugin no tiene pruebas automáticas de dibujo; su validación es manual.
8. Las texturas dependen de `raw.githubusercontent.com`. Si no responde, el patcher no genera un mod
   con texturas y el plugin regenera con las que ya tenga.
9. Una textura es una imagen completa: un parche de FFXIV que cambie la original la deja fuera del
   mod hasta que se rehaga y se publique de nuevo.

## Documentos relacionados

- `PLUGIN.md`: guía de uso y soporte del plugin.
- `COMPATIBILITY.md`: contrato de versiones y fallos.
- `TRANSLATION_MILESTONES.md`: edición del historial Markdown.
- `RELEASE_CHECKLIST.md`: cierre reproducible.
- `RELEASE_SIGNING.md`: firma y verificación.
