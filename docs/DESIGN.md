# FFXIV en Español — diseño técnico

Documento de arquitectura vigente a partir de v0.7.5. Para instrucciones operativas de agentes,
consultar `../AGENTS.md`; para la política de desfase de versiones, `COMPATIBILITY.md`.

## Propósito

Plugin de Dalamud que lee las páginas EXD necesarias de la instalación local de Final Fantasy XIV,
aplica las traducciones al castellano y las muestra en memoria mientras se juega. No modifica la
instalación ni distribuye datos del juego.

El procesamiento vive en el pipeline y en las bibliotecas propias bajo `vendor/`. El pipeline nació
para generar paquetes de Penumbra y conserva ese formato de salida: el plugin le pide el árbol, guarda
las celdas que cambian y descarta el resto. Hasta la v0.7.4 había también un programa de escritorio
(el patcher) que publicaba el `.pmp`.

## Decisiones cerradas

| Área | Decisión |
| --- | --- |
| Distribución | Plugin de Dalamud desde un repositorio propio; un mismo ZIP para todos los sistemas |
| Traducciones | Blob Zstandard (huellas de la fuente + JSONL) embebido en la DLL del plugin |
| Datos FFXIV | Extracción lean desde la instalación del usuario |
| Integridad | Obligatoria; no existe opción para desactivarla |
| Version mismatch | *Best effort* sin confirmación, con las dos versiones a la vista |
| Categorías | Metadatos curados, contadores/enablement derivados del corpus |
| Tests EXD | Fixtures sintéticos generados en código |
| Markdown | Markdig validado y dibujado con ImGui; sin WebView |
| Plugin | Dalamud API 15; reutiliza el pipeline, no duplica parcheo ni verificación |
| Traducción en el plugin | En memoria, sin mods. Lo que no tenga la forma esperada se deja en el idioma del juego |
| Penumbra desde el plugin | Solo para retirar el mod antiguo, por contratos IPC v5 y sin `Penumbra.Api` |
| Versionado | Plugin y corpus comparten versión: un tag, una release |
| Texturas | Opcionales y apagadas por defecto; no van embebidas: se descargan a una caché local desde un repositorio de datos propio |

## Layout

```text
src/
  FFXIVSpanishPatcher.Pipeline/     load → resolve → patch → package → verify; caché y descarga de texturas
  FFXIVSpanishPatcher.Plugin/       plugin de Dalamud: motor, sesión, ventana ImGui y migración
vendor/
  XivSpanish.Core/                  modelos y manifest
  XivSpanish.GameData/              Lumina, EXH/EXD, SeString y patcher binario
  XivSpanish.Packaging/             broadcast, alias, guards y gates
data/
  translations.dat                 corpus runtime versionado
  recommended-game-version.txt     referencia exacta de FFXIV
  translation-milestones.md        historial mostrado por el plugin
tests/
  FFXIVSpanishPatcher.Tests/        unitarias e integración EXD sintética
  FFXIVSpanishPatcher.Plugin.Tests/ motor, migración con fakes, ventana y paquete del plugin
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
`Categorías de traducción`. Sus diez opciones agrupan los redirects por dominio. El plugin
pide siempre todas y aplica la selección del usuario en memoria.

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

Las texturas traducidas (rótulos y logos con texto) son opcionales. No viajan en la
DLL: se publican en el repositorio de datos `FFXIV-Spanish-Textures` y el plugin las baja a una caché
local.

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
paralelo (4 a la vez) verificando cada hash, y borra de la caché lo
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

La baja coincidencia solo puede ignorarse con `BestEffortVersionMismatch`, el modo que usa el plugin.
En modo estricto, el guard conserva su función de detectar una base contaminada o incompatible.

### Salidas

- `Ok`: `.pmp` verificado, sin omisiones.
- `PackagedWithMisses`: `.pmp` verificado y utilizable, con cobertura parcial.
- `NothingToPackage`: ninguna escritura; no se publica paquete vacío.
- `Contaminated`: guard estricto.
- `ValidationFailed`: el temporal no pasó integridad.
- `GameDataError`: no se pudo abrir o leer la instalación.
- `OutputError`: fallo al escribir o promover.

El resultado incluye `PatchStatistics`; el plugin no reconstruye métricas analizando texto.

### Transacción de salida

Cada ejecución usa un staging con GUID y un temporal hermano de la salida. El verificador se ejecuta
siempre sobre ese temporal. Solo un paquete válido reemplaza de forma atómica el destino; cualquier
fallo conserva la salida anterior. Staging y temporales se limpian en `finally`.

## Plugin de Dalamud

`FFXIVSpanishPatcher.Plugin` traduce el juego en memoria. No contiene lógica de parcheo ni de
SeString: el pipeline genera el árbol EXD como siempre, y el plugin guarda de él solo las celdas que
cambian.

### Componentes

```text
Plugin                          punto de entrada; conecta servicios, comando y ventana
TranslationManagerSession       orquestación: carga, configuración, avisos y eventos
TranslationManagerWindow        ventana ImGui; solo dibuja y pide acciones a la sesión
PluginTextureService            manifiesto, caché y descarga de texturas
PluginUpdateCheck               compara la versión instalada con la publicada
Migration/                      retira una vez el mod antiguo de Penumbra
Engine/TranslationEngine        ciclo de vida del motor y estado que muestra la ventana
Engine/TextCache                ejecuta el pipeline y escribe `texts.bin`
Engine/GameCode                 firmas, desplazamientos y comprobaciones de forma
Engine/GameHooks                enganches: filas, textos compuestos y escritura en pantalla
Engine/RowStore                 filas cargadas con sus dos textos
Engine/ScreenRefresher          cambia lo que ya está dibujado
Engine/TextureTranslation       texturas dobles, traducida y original
Engine/CrashGuard               no traduce tras dos cierres seguidos al arrancar
```

### Textos

`texts.bin` se prepara fuera del hilo del juego y lleva una marca con la versión del plugin, la del
juego y el SHA-256 del corpus. Mientras coincida, se abre sin rehacer nada.

Cuando el juego guarda una fila, el plugin cambia su bloque por otro más grande con los dos textos.
Cada celda apunta a uno u otro, así que cambiar de idioma es reescribir un número por celda y ningún
puntero queda colgando. El bloque sale del asignador del juego, que es quien lo libera. Las filas
cargadas antes que el plugin se adoptan recorriendo las hojas en memoria, repartido en varios
fotogramas.

El juego guarda filas desde cualquier hilo. Al apagar la traducción o descargar el plugin, puede quedar
una llamada a medias: `texts.bin` sigue abierto hasta que acaba la última lectura en curso.

### Pantalla

Cambiar las filas no cambia lo ya dibujado. Al pulsar y al soltar, `ScreenRefresher` recorre los
textos visibles y busca la pareja de cada uno: su celda, el mismo texto compuesto en el otro idioma,
o la celda de la que salió un texto partido, recortado o con otras mayúsculas.

Un texto como «No» es igual en los dos idiomas en cientos de celdas y traduce «Cancel» en unas pocas.
Al generar `texts.bin` se anotan los que coinciden más veces de las que traducen, y en pantalla se
dejan como están salvo que se sepa de qué celda salen. Con la tecla mantenida, un texto que ya enseña
su original no se vuelve a buscar.

- **Textos compuestos**: cuando el juego evalúa una plantilla, el plugin la evalúa otra vez en el
  otro idioma con los mismos parámetros y guarda la pareja.
- **Nombres**: se piden de nuevo al juego y solo se cambian si el actual era el que él construye. Un
  nombre elegido por un jugador no se toca.
- **Títulos y tooltips**: se marcan para que el juego los rehaga.

Una categoría apagada mantiene su original en las filas y no guarda parejas, para que nada la
devuelva al castellano.

### Fallos

Las firmas y formas de memoria se comprueban antes de usarse. Si falla algo básico, no se engancha
nada. Si falla una parte accesoria (composición, nombres, títulos, tooltips, texturas), se apaga solo
esa. Ninguna excepción cruza al código del juego. El detalle está en
[`COMPATIBILITY.md`](COMPATIBILITY.md).

Al descargar el plugin, la pantalla y las filas vuelven al original y los bloques se quedan hasta que
el juego los libera.

### Aviso de versión nueva

Dalamud no indica a un plugin si tiene una actualización pendiente, y el usuario puede tener las
actualizaciones desactivadas o ignorarlas. Un plugin antiguo sigue funcionando, pero con
traducciones antiguas. Por eso, una vez por carga, el plugin descarga el mismo
`dalamud/pluginmaster.json` del que Dalamud lo instala y compara su `AssemblyVersion` con la del
ensamblado en ejecución.

- La consulta corre en paralelo a la carga y nunca la bloquea.
- Solo avisa de una versión estrictamente mayor; no ofrece retroceder tras un rollback.
- Cualquier fallo de red o de formato se ignora en silencio.
- No se hace en compilaciones de desarrollo: plugin cargado como dev plugin o versión `0.0.0`.
- No envía ningún dato del usuario. La única otra conexión del plugin es la descarga de texturas.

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
texto (`SourceFingerprint`). El texto ya está en el juego del usuario, así que el pipeline lo lee de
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
  → recurso del plugin
```

Las texturas siguen otro camino: no son un recurso embebido. Su fuente (`.psd`) vive en
`FFXIV-Spanish` y su forma publicada, en `FFXIV-Spanish-Textures`; ver
[Texturas](#texturas). La caché está en la carpeta de configuración del plugin.

CI no reconstruye el corpus. Consume exactamente el blob versionado.

## Build y dependencias

El SDK está fijado por `global.json`. No se versionan `packages.lock.json`; CI y release usan restore
normal, que resuelve las dependencias transitivas según las versiones declaradas en los proyectos.

El plugin usa `Dalamud.NET.Sdk` y compila contra los ensamblados de Dalamud que encuentra en
`DALAMUD_HOME` o en la instalación local de XIVLauncher. Son solo referencia de compilación; CI los
descarga de la distribución oficial y nunca se redistribuyen.

## Estrategia de pruebas

- pipeline y outcomes con backend en memoria;
- EXD sintético para parcheo, broadcast, aliases e integridad;
- hojas/páginas ausentes, `misses`, mismatch y cero aplicadas;
- promoción transaccional y preservación de salida;
- detector de juego/versiones;
- Markdown válido e inseguro;
- plugin: filas y texturas sobre memoria falsa que detecta liberaciones erróneas, búsqueda de textos
  de pantalla, guardián, migración con fakes, modelo de la ventana y contenido del ZIP;
- plugin, con `FFXIV_GAME_DIR`: firmas en el ejecutable instalado y todas las páginas del corpus
  cargadas, alternadas y liberadas;
- texturas: `.psd` y `.tex` sintéticos generados en código, manifiesto, caché y descarga contra un
  servidor HTTP falso, con cortes, hashes erróneos y reanudación.

No se aceptan fixtures reales de FFXIV.

## Riesgos residuales

1. CI no sustituye una prueba manual con el juego real.
2. Un resultado parcial puede traducir menos contenido; la interfaz debe mantener visibles los avisos.
3. Los cambios de estructura EXD pueden requerir soporte nuevo aunque el *best effort* conserve el
   resto.
4. El plugin depende del código del juego y del nivel de API de Dalamud. Un parche puede dejar el
   juego sin traducir hasta publicar una versión nueva.
5. La ventana del plugin no tiene pruebas automáticas de dibujo; su validación es manual.
6. Las texturas dependen de `raw.githubusercontent.com`. Si no responde, el plugin usa las que ya tenga.
7. Una textura es una imagen completa: un parche de FFXIV que cambie la original la deja sin usar
   hasta que se rehaga y se publique de nuevo.

## Documentos relacionados

- `PLUGIN.md`: guía de uso y soporte del plugin.
- `COMPATIBILITY.md`: contrato de versiones y fallos.
- `TRANSLATION_MILESTONES.md`: edición del historial Markdown.
- `RELEASE_CHECKLIST.md`: cierre reproducible.
