# FFXIV en Español — diseño técnico

> Código bajo AGPL-3.0, de Jade Arkadian y el proyecto «FFXIV en Español». Si vas a reutilizarlo en
> otro proyecto, lee antes «Reusing this code in another project» en `../AGENTS.md`.

Documento de arquitectura vigente a partir de v0.7.5. Para instrucciones operativas de agentes,
consultar `../AGENTS.md`; para la política de desfase de versiones, `COMPATIBILITY.md`.

## Propósito

Plugin de Dalamud que lee las páginas EXD necesarias de la instalación local de Final Fantasy XIV,
aplica las traducciones al castellano y las muestra en memoria mientras se juega. No modifica la
instalación ni distribuye datos del juego.

El procesamiento vive en el pipeline y en `XivSpanish.GameData`. El pipeline nació para generar
paquetes de Penumbra. Ahora solo escribe las páginas EXD parcheadas: el plugin guarda las celdas que
cambian y descarta el resto. Hasta la v0.7.4 había también un programa de escritorio (el patcher)
que publicaba el `.pmp`.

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
  FFXIVSpanishPatcher.Pipeline/     load → resolve → patch → verify → write; caché y descarga de texturas
  FFXIVSpanishPatcher.Plugin/       plugin de Dalamud: motor, sesión, ventana ImGui y migración
  XivSpanish.GameData/              Lumina, EXH/EXD, SeString y patcher binario (compartido)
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

`XivSpanish.GameData` se comparte con `FFXIV-Spanish`, que extrae el corpus con él: los dos deben leer
los textos igual. Se sincroniza a mano, según `src/XivSpanish.GameData/SHARED.md`.

## Pipeline

### Abstracciones

```text
ITranslationSource      carga corpus embebido o fixtures
IBaseExdSource          páginas y textos originales: juego instalado o EXD sintético
PatchPipeline           orquesta y emite PipelineEvent
```

### Flujo

```mermaid
flowchart LR
  A["Cargar corpus"] --> D["Resolver hojas, filas y páginas"]
  D --> C["Leer EXD y pasar el SeString gate"]
  C --> E["Aplicar replacements"]
  E --> H["Verificar la página"]
  H --> G["Escribir en una carpeta temporal"]
  G --> F["Guard de contaminación"]
  F --> I["Promover atómicamente"]
```

`IBaseExdSource.ResolveExd` devuelve `Resolved`, `MissingSheet` o `UnresolvedRow`. El pipeline sigue
con las páginas válidas, emite sus avisos y devuelve estadísticas estructuradas.

### Salida

Una página EXD parcheada por archivo, en su ruta del juego (`exd/...`). Cada una pasa
`ExdPage.FindStructuralProblem` antes de escribirse: el juego se fía de sus offsets, así que una página
que no cuadra se queda en el idioma del juego. Las categorías no afectan a la salida. El plugin aplica la
selección del usuario en memoria.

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
                            codifica BC7 pensado para zstd, deriva la gemela de baja resolución
  → FFXIV-Spanish-Textures  manifest.json + tex/<ruta del juego>.zst (zstd por fichero)
                            + dict/<nombre>.zst (diccionario compartido por estilo)
  → TextureDownloader       solo lo que falta o ha cambiado; reanudable
  → TextureCache            carpeta local con su índice
  → SpanishTextures         las lee de la caché cuando el juego carga cada una
```

`manifest.json` (esquema 2) lista por textura su ruta de juego, SHA-256 y tamaño del fichero
comprimido, el SHA-256 de la textura original contra la que se hizo y, si lo usa, el nombre de su
diccionario. Un esquema más nuevo que el
conocido se rechaza entero. `TextureDownloader` compara el manifiesto con la caché, descarga en
paralelo (8 a la vez) verificando cada hash, y borra de la caché lo
que ya no se publica. Son miles de ficheros pequeños: el tiempo lo manda la espera de cada petición, no
los megabytes. Por eso el plugin pide solo una de las dos resoluciones, la que indica la opción
`UiAssetType` del juego (`TextureManifest.ForResolution`). Un rótulo publicado en un solo tamaño se
descarga siempre, y si la opción no se puede leer se descargan los dos.

Un bloque BC7 ocupa 16 bytes tenga lo que tenga, así que lo que pesa una textura publicada depende de
cuánto se repite. `RdoEncoder` elige para cada bloque de 4x4 la opción con menor «error + bits que
costará tras zstd»: la codificación normal, un ajuste propio, copiar un bloque anterior o reutilizar la
mitad de uno. El resultado es BC7 corriente y ningún bloque queda visiblemente peor que con la
codificación normal. Medido con las 4723 texturas: 337,4 → 181,9 MB. El color de los píxeles
transparentes también cuenta un poco: el `.psd` suele guardar negro ahí, y al escalar la interfaz el
juego lo mezcla con el borde del rótulo.

Un diccionario son los bloques distintos de unas decenas de texturas ya publicadas de un mismo estilo,
cada uno una sola vez: el plugin lo tiene en memoria mientras se juega, y con los repetidos ocupaba
nueve veces más sin ahorrar descarga. El resto del grupo se comprime contra él: cada textura sigue
siendo un fichero, la descarga por diferencias no cambia y el lote ocupa en torno a un 24 % menos (medido: 52,4 → 39,8 MiB con 682
ficheros, diccionario incluido). `dictionaries.json`, en el repositorio de datos, dice qué prefijos
de ruta comparten diccionario; el exportador lo construye la primera vez a partir de lo publicado y
**no lo vuelve a generar nunca**. Lo que el juego añada o cambie después no lo invalida: una
textura rehecha se recomprime contra el mismo diccionario, un estilo nuevo recibe otro con otro
nombre y una textura suelta se publica sin ninguno. El cliente baja primero los diccionarios que
le faltan, los verifica igual que una textura y borra los que nada en la caché usa ya. La ventana
de compresión es de 32 MiB (`TextureCodec.WindowLog`), así que un diccionario no pasa de 24 MiB.

Las texturas no pasan por el pipeline. Antes de usar una, `SpanishTextures` compara el hash de la
original del juego con el del manifiesto: si un parche de FFXIV la ha cambiado, la textura se queda en
el idioma del juego en vez de sustituir una imagen que ya no es la misma.

Si coincide menos de la mitad de los textos, se conservan las páginas válidas y se avisa en el log. Si no
coincide ninguno, la preparación falla.

### Salidas

- `Ok`: páginas escritas, sin omisiones.
- `PackagedWithMisses`: páginas escritas y utilizables, con cobertura parcial.
- `NothingToPackage`: no hay ninguna página que escribir.
- `Contaminated`: ningún texto coincide con el juego.
- `ValidationFailed`: no se pudo cargar el corpus.
- `GameDataError`: no se pudo leer ninguna página del juego.
- `OutputError`: fallo al escribir o promover.

El resultado incluye `PatchStatistics`. El resumen de lo omitido va al log. Si falla, el último aviso de error del pipeline va al log y al
diagnóstico del plugin.

### Transacción de salida

Cada ejecución escribe en un staging con GUID, y solo si termina bien se mueve al destino, que no puede
existir antes. El staging se limpia en `finally`.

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
Engine/TextCache                ejecuta el pipeline y escribe `texts-*.bin`
Engine/GameCode                 firmas, desplazamientos y comprobaciones de forma
Engine/GameHooks                enganches: filas, textos compuestos y escritura en pantalla
Engine/RowStore                 filas cargadas con sus dos textos
Engine/ScreenRefresher          cambia lo que ya está dibujado
Engine/TextureTranslation       texturas dobles, traducida y original
Engine/UldLayouts               ventanas sin sitio para el castellano y cómo se mueven sus nodos
Engine/LayoutHook               da al juego el .uld en memoria con esos nodos movidos
```

### Textos

Los textos se preparan fuera del hilo del juego y llevan una marca con la versión del plugin, la del
juego y el SHA-256 del corpus. Mientras coincida, se abren sin rehacer nada.

Dos clientes del juego abiertos comparten carpeta:

- Solo uno prepara los textos: `texts.lock` hace esperar al otro, que después usa los mismos.
- El nombre del archivo, `texts-<hash de la marca>.bin`, cambia con cada versión. Windows no deja
  reemplazar un archivo abierto, y un cliente puede actualizar el plugin mientras el otro sigue con la
  versión anterior. La siguiente preparación borra los que ya nadie usa.
- Solo uno descarga texturas: `TextureCache.lock` hace esperar al otro, que después usa las mismas.

Cuando el juego guarda una fila, el plugin cambia su bloque por otro más grande con los dos textos.
Cada celda apunta a uno u otro, así que cambiar de idioma es reescribir un número por celda y ningún
puntero queda colgando. El bloque sale del asignador del juego, que es quien lo libera. Las filas
cargadas antes que el plugin se adoptan recorriendo las hojas en memoria, repartido en varios
fotogramas.

El juego guarda filas desde cualquier hilo. Al apagar la traducción o descargar el plugin, puede quedar
una llamada a medias: el archivo de textos sigue abierto hasta que acaba la última lectura en curso.

### Pantalla

Cambiar las filas no cambia lo ya dibujado. Al pulsar y al soltar, `ScreenRefresher` recorre los
textos visibles y busca la pareja de cada uno: su celda, el mismo texto compuesto en el otro idioma,
o la celda de la que salió un texto partido, recortado o con otras mayúsculas.

Un texto como «No» es igual en los dos idiomas en cientos de celdas y traduce «Cancel» en unas pocas.
Al preparar los textos se anotan los que coinciden más veces de las que traducen, y en pantalla se
dejan como están salvo que se sepa de qué celda salen. Con la tecla mantenida, un texto que ya enseña
su original no se vuelve a buscar.

- **Textos compuestos**: cuando el juego evalúa una plantilla, el plugin la evalúa otra vez en el
  otro idioma con los mismos parámetros y guarda la pareja.
- **Nombres**: se piden de nuevo al juego y solo se cambian si el actual era el que él construye. Un
  nombre elegido por un jugador no se toca.
- **Títulos y tooltips**: se marcan para que el juego los rehaga.

Una categoría apagada mantiene su original en las filas y no guarda parejas, para que nada la
devuelva al castellano.

### Diseño de ventanas

Algunas ventanas no tienen sitio para el texto en castellano. `data/ui-layouts.json`, en FFXIV-Spanish,
lista sus nodos con la posición original y la nueva. `BlobBuilder sync` lo convierte aquí en
`data/ui-layouts.dat`, un `UiLayoutBlob` sin las notas y comprimido con Zstandard que el plugin lleva
embebido. Cuando el juego monta la ventana o repite un componente, como las filas de una lista,
`LayoutHook` cambia esos bytes en la copia en memoria de su propio `.uld` y los restaura al terminar:
no se distribuye ni se modifica ningún archivo del juego.

- Si un nodo no está donde se espera, por ejemplo tras un parche, la ventana queda como la original.
- El diseño es el mismo en los dos idiomas: la tecla del original no lo cambia.
- Una ventana ya abierta conserva su diseño hasta que se vuelve a abrir.

### Fallos

Las firmas y formas de memoria se comprueban antes de usarse. Si falla algo básico, no se engancha
nada. Si falla una parte accesoria (composición, nombres, títulos, tooltips, texturas, diseño de
ventanas), se apaga solo esa. Ninguna excepción cruza al código del juego. El detalle está en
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

- pipeline y outcomes con páginas del juego en memoria;
- EXD sintético para parcheo, broadcast, aliases e integridad;
- hojas/páginas ausentes, `misses`, mismatch y cero aplicadas;
- promoción transaccional y preservación de salida;
- lector de la versión del juego;
- Markdown válido e inseguro;
- plugin: filas y texturas sobre memoria falsa que detecta liberaciones erróneas, búsqueda de textos
  de pantalla, migración con fakes, modelo de la ventana y contenido del ZIP;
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
