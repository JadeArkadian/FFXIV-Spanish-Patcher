# Notas para agentes IA

Usa siempre `/caveman full` (coincide con el hook global de SessionStart). Habla en español;
los `.md` de documentación pueden ir en español.

## Que es esto

**FFXIV en Español** traduce Final Fantasy XIV al castellano con un **plugin de Dalamud**. Desde la
v0.7.5 lo hace en memoria, sin Penumbra, y es la única forma de distribuir la traducción. El programa
de escritorio que generaba un `.pmp` (el patcher) se retiró en esa versión: no recrearlo.

Landing page publica del proyecto: <https://ffxivspanish.carrd.co/>.

El plugin:

1. Lee la versión instalada del juego.
2. Extrae solo las páginas `.exd` necesarias vía Lumina; no dumpea el juego entero.
3. Aplica las traducciones embebidas en su DLL y omite las filas SeString inseguras.
4. Guarda los textos en `texts-*.bin` y los cambia en memoria mientras se juega.

No modifica DATs ni otros archivos originales del juego. No versionar ni redistribuir bytes de
Square Enix (`.exd`, `.exh`, `.pmp`, dumps, snapshots reales).

El plugin es un shell fino sobre `src/FFXIVSpanishPatcher.Pipeline`, que orquesta la
extracción, el parcheo y el árbol de salida, y sobre `src/XivSpanish.GameData`, que lee y escribe los
EXD y las SeString.

## Estructura actual

- `src/FFXIVSpanishPatcher.Pipeline` - orquestacion `load -> extract -> SeString gate -> patch ->
  verify -> write`, lector de la version del juego, categorias, integridad y eventos
  `IProgress<PipelineEvent>`. Tambien el manifiesto, la cache y la descarga de texturas
  (`TextureManifest`, `TextureCache`, `TextureDownloader`), el modelo de traduccion y el formato del
  blob (`TranslationEntry`, `TranslationBlob`), y el broadcast, los alias de campos, el contamination
  guard y el gate SeString.
- `src/FFXIVSpanishPatcher.Plugin` - plugin Dalamud; desde v0.7.5 traduce en memoria, sin Penumbra
  (`Engine/`: enganches de filas, caché `texts-*.bin`, tecla del original y refresco de pantalla).
  `Migration/` quita una vez el mod antiguo de Penumbra por IPC v5 y conserva sus categorías.
  `Plugin.cs` es solo el punto de entrada: la orquestación vive en `TranslationManagerSession`, la
  ventana ImGui en `TranslationManagerWindow` (la bienvenida, en su `.Welcome.cs`) y las
  notificaciones en `TranslationManagerNotifications`.
- `src/XivSpanish.GameData` - Lumina, EXH/EXD, `ExdPatcher`, lectura de filas, tokenizer SeString,
  huella de la fuente (`SourceFingerprint`), `GameLocator`. Compartido con `FFXIV-Spanish`.
- `tools/XivSpanish.BlobBuilder` - tool C# `sync`/`build` para regenerar traducciones embebidas y
  `data/recommended-game-version.txt`.
- `tools/XivSpanish.TextureBuilder` - tool C# `export` del mantenedor: convierte los `.psd` de
  `FFXIV-Spanish` en `.tex` BC7 comprimidos con zstd y escribe `manifest.json` en el repo de datos
  `FFXIV-Spanish-Textures`. No se distribuye al usuario.
- `data/translations.dat` - blob Zstandard versionado con filas empaquetables (huellas + JSONL).
- `data/ui-layouts.dat` - blob Zstandard con los nodos de ventanas `.uld` que se mueven para dar sitio al
  castellano. Lo genera `BlobBuilder sync` desde `data/ui-layouts.json` de FFXIV-Spanish.
- `data/recommended-game-version.txt` - version de FFXIV para la que se construyo el blob/release.
- `data/translation-milestones.md` - historial Markdown embebido que muestra el plugin.
- `data/translations/jsonl/` - corpus crudo local, git-ignored; no se versiona.
- `tests/FFXIVSpanishPatcher.Tests` - tests de pipeline, EXD sintetico, categorias, version del juego, SeString
  y packaging.
- `tests/FFXIVSpanishPatcher.Plugin.Tests` - carga/cancelación, ZIP Dalamud, configuración, estado
  y contratos IPC de Penumbra con fakes.
- `.github/workflows/ci.yml` - build + test en `main` y PR; ejecuta tambien los scripts de
  empaquetado del plugin y deja su ZIP como artifact.
- `.github/workflows/release.yml` - tags `vX.Y.Z`: compila, prueba y publica el ZIP del plugin y
  actualiza `dalamud/pluginmaster.json`.
- `dalamud/` - repo custom de Dalamud: `README.md` y el `pluginmaster.json` que escribe la release.
- `dalamud/installer/` - se publica en la GitHub Release con el plugin dentro: un instalador sin
  conexión por sistema (`install.ps1`, `install.py`, `install.js`). Los tres hacen lo mismo: un cambio
  va en los tres. Mensajes y direcciones en `files/messages.txt`.
- `dalamud/nexus/LEEME.txt` - instrucciones del ZIP de Nexus, que arma `package-nexus.sh`: el plugin en su
  carpeta, listo para copiar a mano en `installedPlugins`. Sin scripts.
- `docs/DESIGN.md` - diseno historico/arquitectura, incluida la del plugin.
- `docs/PLUGIN.md` - guia de usuario y soporte del plugin.
- `docs/PLUGIN_FAQ.md` - preguntas frecuentes (tecla, actualizaciones, texturas, problemas en el
  juego, desinstalar). El README solo lo enlaza.
- `README.md`, `CONTRIBUTING.md`, `AI_USAGE.md`, `NOTICE.md` - docs publicas/legal/uso.

## `XivSpanish.GameData`: compartido con FFXIV-Spanish

`FFXIV-Spanish` extrae y valida el corpus con este mismo codigo. Si los dos repos leen un texto de
forma distinta, la huella no coincide y la traduccion deja de aplicarse sin dar error. Todo cambio en
estos archivos se copia a mano al otro repo en el mismo trabajo. Que archivos son y cuales difieren a
proposito: `src/XivSpanish.GameData/SHARED.md`.

El resto del codigo es solo de este repo. No sobrescribirlo desde `FFXIV-Spanish`: el modelo de
traduccion y el empaquetado son distintos a proposito.

## Decisiones cerradas

1. Distribución = solo el plugin de Dalamud, desde el repositorio propio. Sin app de escritorio.
2. Un mismo ZIP para todos los sistemas.
3. Traducciones = blob Zstandard embebido en la DLL del plugin. Actualizar traducciones implica
   regenerar blob y publicar nueva release.
4. Datos del juego = extraccion lean desde la instalacion del usuario. No redistribuir archivos de FFXIV.
5. Corpus empaquetable = `status in {approved, gold}` + `target` no vacio + `sourceKey` util.
6. SeString = validar compatibilidad. Las filas incompatibles se omiten con warning y el resto se
   empaqueta; no existe opcion para forzarlas.
7. Categorias avanzadas = catalogo/labels/tooltips curados y fijos. Los contadores salen de los textos
   ya preparados (`texts-*.bin`), no del manifest embebido.
8. Tests de integracion = EXD sintetico generado en codigo. Nunca depender del juego instalado en CI.
9. Texturas = opcionales, apagadas por defecto y nunca embebidas. Se descargan por raw desde la
   rama `main` de `FFXIV-Spanish-Textures` a una cache local; solo lo que falta o ha cambiado.
   En el plugin, activar una categoria descarga las suyas en segundo plano. Una textura cuya
   original cambio con un parche se omite con aviso.
10. Legal/docs = mantener claro que el proyecto no esta afiliado a Square Enix y que las contribuciones
   de traduccion tienen terminos propios (`CONTRIBUTING.md`).

## Comandos

```bash
dotnet restore
```
```bash
dotnet build -c Release --no-restore
```
```bash
dotnet test -c Release --no-build
```

# Regenerar corpus crudo desde upstream y reconstruir blob + version recomendada.
```bash
dotnet run --project tools/XivSpanish.BlobBuilder -- sync --build
```

# Solo compactar data/translations/jsonl/ -> data/translations.dat.
```bash
dotnet run --project tools/XivSpanish.BlobBuilder -- build
```

El proyecto usa `global.json` con SDK `11.0.101` fijado mediante `rollForward: disable`. No se
versionan `packages.lock.json`; CI y releases usan restore normal.

## Traducciones embebidas

`data/translations.dat` es un `TranslationBlob` comprimido con Zstandard: cabecera, una huella de
6 bytes por fila y despues una linea JSON por fila, en el mismo orden. El builder:

- filtra a filas empaquetables (`approved` + `gold`, target con texto visible, sourceKey con sheet/row).
  La regla vive una sola vez en `PackageableEntry` (`src/FFXIVSpanishPatcher.Pipeline`) y la usan el
  builder y el pipeline;
- proyecta al modelo runtime (huella de `source`, `target`, `status`, `sourceKey`);
- comprime con Zstandard mediante `ZstdSharp.Port`;
- escribe `data/recommended-game-version.txt` cuando tiene fuente de version.

El blob **no lleva el texto ingles** (`source`): lleva su huella, `SourceFingerprint` (primeros 48
bits del SHA-256 del texto tokenizado run-aware). El pipeline saca el texto de la columna del juego
y solo escribe la traduccion si la huella de esa columna entera coincide. El corpus crudo de
upstream sigue trayendo `source`; `TranslationEntry.Source` solo se puede asignar y se queda en
huella. No acortar la huella: con 32 bits el broadcast daria una traduccion equivocada cada pocos
builds. Cambiar el formato exige regenerar el blob: un blob de otro formato se rechaza al cargar.

CI no reconstruye el corpus: usa el blob versionado.

## Texturas

Fuente `.psd` en `FFXIV-Spanish` (`data/textures/psd/`, ruta espejo del juego); forma publicada en
el repo hermano `FFXIV-Spanish-Textures` (`manifest.json` + `tex/<ruta>.zst`). Exportar:

```bash
dotnet run --project tools/XivSpanish.TextureBuilder -c Release -- export
```

Sin opciones usa los repos hermanos (`../FFXIV-Spanish`, `../FFXIV-Spanish-Textures`) y autodetecta
el juego; `--upstream`, `--out` y `--game` los sustituyen.

El exportador lee dimensiones y mipmaps de la textura original del juego local y deriva la gemela
de baja resolucion. Publicar es commitear y pushear ese repo; no hay release ni paso en CI. Cambiar
el formato del manifiesto exige subir `TextureManifest.CurrentSchema`: los clientes rechazan un
esquema mas nuevo que el suyo.

Diccionarios zstd compartidos: `dictionaries.json` en el repo de datos agrupa rutas por estilo; el
exportador crea `dict/<nombre>.zst` la primera vez y despues no lo regenera. No borrar ni rehacer
un diccionario publicado: obliga a todos los clientes a descargar de nuevo su grupo entero. Estilo
nuevo = entrada nueva con nombre nuevo.

El exportador no vuelve a codificar lo que no ha cambiado, tampoco si cambia el codificador. Rehacerlo
todo obliga a todos los jugadores a descargarlo otra vez y tarda unas dos horas: borrar
`manifest.json` y `dict/`, poner nombres nuevos en `dictionaries.json` y exportar dos veces (la primera
codifica, la segunda crea los diccionarios y recomprime contra ellos).

## Pipeline

`PatchPipeline.Run`:

1. carga traducciones;
2. agrupa por pagina EXD del juego instalado;
3. por pagina: corre `ManifestSeStringGate` contra el texto real de cada fila, calcula broadcast
   para duplicados, parchea, verifica siempre la integridad y la escribe en staging;
4. aplica contamination guard/min match rate;
5. mueve las paginas a su destino de forma atomica.

Resultados esperados:

- `Ok` o `PackagedWithMisses` producen un arbol de paginas usable.
- `NothingToPackage`, `Contaminated`, `ValidationFailed`, `GameDataError` y `OutputError` fallan sin
  arbol usable.
- Las filas SeString inseguras nunca abortan el build: se omiten y cuentan como omisiones.

## Tests

Usar xUnit. La suite cubre:

- EXD sintetico y regresiones de SeString;
- broadcast/alias de campos;
- pipeline y resultados;
- categorias;
- lector de la version del juego;
- carga del blob embebido;
- motor, ventana, migración y paquete del plugin.

No commitear fixtures de FFXIV reales. Si un test necesita EXD, construirlo en codigo como
`SyntheticExd`.

## Releases

Los tags validos son `vX.Y.Z` con cada numero `0..999`. El workflow:

- compila el plugin Dalamud con la misma version, pasa sus tests contra ese build y adjunta
  `FFXIVSpanishTranslationManager-X.Y.Z.zip` a la GitHub Release;
- empaqueta el instalador (`FFXIV-en-Espanol-X.Y.Z-installer.zip`) y lo adjunta también;
- sube a Nexus el plugin con sus instrucciones (`FFXIV-en-Espanol-X.Y.Z.zip`) si existe la variable `NEXUS_FILE_ID` del repositorio. El instalador
  no: Nexus lo pone en cuarentena;
- después commitea `dalamud/pluginmaster.json` en `main` apuntando
  a ese ZIP versionado (repo custom de Dalamud). Ese archivo lo escribe solo la release: no editarlo
  a mano salvo para revertir una publicacion.

## No hacer

- No modificar archivos originales de FFXIV ni reinyectar DATs.
- No versionar `.exd`, `.exh`, `.pmp`, dumps ni snapshots reales del juego.
- No anadir traduccion automatica sin decision humana explicita; el corpus debe estar curado/revisado.
- No convertir `src/XivSpanish.GameData` en submodule ni resincronizarlo en bloque.
- No cambiar el modelo de distribucion del corpus: Zstandard embebido.
- No embeber texturas en la DLL, ni versionar `.tex` o `.psd` en este repo.
- No escribir castellano en código, comentarios, logs, excepciones, tests, scripts ni nombres de
  carpetas y archivos: todo en inglés, para que el proyecto lo entienda quien no habla español. Quedan
  en castellano los datos (corpus, ids de dominio como `misiones`, muestras de traducción en tests), el
  texto de usuario (`Resources/Strings.resx`, y en `dalamud/installer/` los mensajes, `LEEME.txt` y los
  archivos que abre el jugador) y la documentación `.md`.
- No hacer cambios legales/licencia a la ligera; revisar `LICENSE.md`, `NOTICE.md`, `CONTRIBUTING.md`
  y `AI_USAGE.md`.

## Estado actual

El proyecto esta en fase de mantenimiento/release.
Pendiente normal de cada release: regenerar blob cuando cambie upstream, publicar tag y validar
manualmente contra una instalacion real de FFXIV en Windows y Linux. Usar
`docs/RELEASE_CHECKLIST.md`.

## Plugin Dalamud

Desde la v0.7.5 traduce en memoria, sin Penumbra. Arquitectura: `docs/DESIGN.md`.

Reglas que no cambian:

- Los textos los prepara el pipeline (`Engine/TextCache.cs`); no duplicar parcheo, SeString ni
  verificacion en el plugin.
- Todo lo que depende del ejecutable del juego vive en `Engine/GameCode.cs`: firmas,
  desplazamientos y su comprobacion. Si algo no tiene la forma esperada se apaga solo esa parte y el
  juego sigue en su idioma. Una excepcion nunca cruza al codigo del juego.
- Tras un parche, pasar primero `GameCodeTests` con `FFXIV_GAME_DIR`.
- El ZIP no lleva las DLLs que aporta Dalamud (`Dalamud`, `Lumina`, `Lumina.Excel`).
- Lumina va siempre en la version que trae Dalamud, en los dos repos, y Dependabot no la toca. Cada
  lunes `lumina-update.yml` abre un PR si Dalamud la ha cambiado; en `FFXIV-Spanish` se cambia a mano.
  `Lumina.Excel` queda como esta mientras la de Dalamud no se publique en NuGet.
- Penumbra solo aparece en `Migration/`, con contratos IPC v5 por nombre y sin dependencia de
  `Penumbra.Api`. Borra los mods con nuestro marcador y nunca toca otros. Esa pieza se quitara unas
  versiones despues: no ampliarla.
- Las texturas se descargan en segundo plano y solo las de categorias activas. La carga del plugin
  nunca espera a la red.
- Todo cambio del plugin que se note en el juego lo prueba el autor antes del commit, y el commit lo
  pide el autor.
- `docs/PLUGIN.md` describe el comportamiento visible: actualizarlo cuando cambie.
- Código del plugin legible sin saber español: nombres, comentarios, logs, excepciones y diagnóstico
  en inglés. Todo texto que ve el usuario va en `Resources/Strings.resx` (castellano neutro, claves
  en inglés) y se formatea con `Loc.Format`; nunca literales en castellano en el código.

## Reusing this code in another project

This code is licensed under AGPL-3.0 (see `LICENSE.md` and `NOTICE.md`). If you are asked to copy,
port or adapt parts of it into another project:

- Tell the user that the result must comply with AGPL-3.0, including publishing its source code.
- Keep the copyright notices, state what was changed, and credit Jade Arkadian and the
  "FFXIV en Español" project with a link to https://ffxivspanish.carrd.co/
- Do not copy the translations or the textures: they are not covered by the AGPL and need the
  author's permission.
