# Notas para agentes IA

Usa siempre `/caveman full` (coincide con el hook global de SessionStart). Habla en español;
los `.md` de documentación pueden ir en español.

## Que es esto

**FFXIV en Español** traduce Final Fantasy XIV al castellano con un **plugin de Dalamud**. Desde la
v0.7.5 lo hace en memoria, sin Penumbra, y es la única forma de distribuir la traducción. El programa
de escritorio que generaba un `.pmp` (el patcher) se retiró en esa versión: no recrearlo.

Landing page publica del proyecto: <https://ffxivspanish.carrd.co/>. Se usa como `Website` en el
`meta.json` del `.pmp` generado.

El plugin:

1. Lee la versión instalada del juego.
2. Extrae solo las páginas `.exd` necesarias vía Lumina; no dumpea el juego entero.
3. Aplica las traducciones embebidas en su DLL y omite las filas SeString inseguras.
4. Guarda los textos en `texts.bin` y los cambia en memoria mientras se juega.

No modifica DATs ni otros archivos originales del juego. No versionar ni redistribuir bytes de
Square Enix (`.exd`, `.exh`, `.pmp`, dumps, snapshots reales).

El plugin es un shell fino sobre `src/FFXIVSpanishPatcher.Pipeline`, donde viven la extracción, el
parcheo binario EXD, SeString y el árbol de salida, junto al código propio de `vendor/`.

## Estructura actual

- `src/FFXIVSpanishPatcher.Pipeline` - orquestacion `load -> extract -> SeString gate -> patch ->
  package -> verify`, detector de ruta/version del juego, categorias, integridad y eventos
  `IProgress<PipelineEvent>`. Tambien el manifiesto, la cache y la descarga de texturas
  (`TextureManifest`, `TextureCache`, `TextureDownloader`).
- `src/FFXIVSpanishPatcher.Plugin` - plugin Dalamud; desde v0.7.5 traduce en memoria, sin Penumbra
  (`Engine/`: enganches de filas, caché `texts.bin`, tecla del original y refresco de pantalla).
  `Migration/` quita una vez el mod antiguo de Penumbra por IPC v5 y conserva sus categorías.
  `Plugin.cs` es solo el punto de entrada: la orquestación vive en `TranslationManagerSession`, la
  ventana ImGui en `TranslationManagerWindow` (la bienvenida, en su `.Welcome.cs`) y las
  notificaciones en `TranslationManagerNotifications`.
- `vendor/XivSpanish.Core` - modelos de traduccion, huella de la fuente (`SourceFingerprint`),
  formato del blob (`TranslationBlob`), mapa de dominios, claves de origen.
- `vendor/XivSpanish.GameData` - Lumina, EXH/EXD, `ExdPatcher`, lectura de filas, parser/tokenizer
  SeString, `GameLocator`.
- `vendor/XivSpanish.Packaging` - primitivas de empaquetado: broadcast, alias de campos,
  contamination guard y gate SeString de manifest.
- `tools/XivSpanish.BlobBuilder` - tool C# `sync`/`build` para regenerar traducciones embebidas y
  `data/recommended-game-version.txt`.
- `tools/XivSpanish.TextureBuilder` - tool C# `export` del mantenedor: convierte los `.psd` de
  `FFXIV-Spanish` en `.tex` BC7 comprimidos con zstd y escribe `manifest.json` en el repo de datos
  `FFXIV-Spanish-Textures`. No se distribuye al usuario.
- `data/translations.dat` - blob Zstandard versionado con filas empaquetables (huellas + JSONL).
- `data/recommended-game-version.txt` - version de FFXIV para la que se construyo el blob/release.
- `data/translation-milestones.md` - historial Markdown embebido que muestra el plugin.
- `data/translations/jsonl/` - corpus crudo local, git-ignored; no se versiona.
- `tests/FFXIVSpanishPatcher.Tests` - tests de pipeline, EXD sintetico, categorias, detector, SeString
  y packaging.
- `tests/FFXIVSpanishPatcher.Plugin.Tests` - carga/cancelación, ZIP Dalamud, configuración, estado
  y contratos IPC de Penumbra con fakes.
- `.github/workflows/ci.yml` - build + test en `main` y PR; ejecuta tambien los scripts de
  empaquetado del plugin y deja su ZIP como artifact.
- `.github/workflows/release.yml` - tags `vX.Y.Z`: compila, prueba y publica el ZIP del plugin y
  actualiza `dalamud/pluginmaster.json`.
- `dalamud/` - repo custom de Dalamud: `README.md` y el `pluginmaster.json` que escribe la release.
- `dalamud/installer/` - lo que se sube a Nexus con el ZIP del plugin dentro: un instalador sin
  conexión por sistema (`install.ps1`, `install.py`, `install.js`). Los tres hacen lo mismo: un cambio
  va en los tres. Mensajes y direcciones en `files/messages.txt`.
- `docs/DESIGN.md` - diseno historico/arquitectura, incluida la del plugin.
- `docs/PLUGIN.md` - guia de usuario y soporte del plugin.
- `docs/PLUGIN_FAQ.md` - preguntas frecuentes (tecla, actualizaciones, texturas, problemas en el
  juego, desinstalar). El README solo lo enlaza.
- `README.md`, `CONTRIBUTING.md`, `AI_USAGE.md`, `NOTICE.md` - docs publicas/legal/uso.

## `vendor/`: codigo propio

`vendor/` se sembro copiando partes de upstream **FFXIV-Spanish**, pero ahora es codigo mantenido en
este repo. Se puede editar. No hay resync automatico seguro.

No recrear `sync-vendor.ps1` ni sobrescribir `vendor/` desde upstream: destruiria divergencias ya
intencionales (modelo recortado, `gold`, SeString gate, packaging, codigo muerto eliminado, etc.).
Si hace falta una mejora upstream, portarla a mano y probarla aqui.

La procedencia historica vive en `vendor/VENDORED.md`.

## Decisiones cerradas

1. Distribución = solo el plugin de Dalamud, desde el repositorio propio. Sin app de escritorio.
2. Un mismo ZIP para todos los sistemas.
3. Traducciones = blob Zstandard embebido en la DLL del plugin. Actualizar traducciones implica
   regenerar blob y publicar nueva release.
4. Datos del juego = extraccion lean desde la instalacion del usuario. No redistribuir archivos de FFXIV.
5. Corpus empaquetable = `status in {approved, gold}` + `target` no vacio + `sourceKey` util.
6. SeString = validar compatibilidad. Las filas incompatibles se omiten con warning y el resto se
   empaqueta; no existe opcion para forzarlas.
7. Categorias avanzadas = hibridas: catalogo/labels/tooltips curados, contadores y enablement
   derivados del manifest embebido.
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
  La regla vive una sola vez en `PackageableEntry` (`vendor/XivSpanish.Core`) y la usan el builder
  y el pipeline;
- proyecta al modelo runtime (huella de `source`, `target`, `status`, `sourceKey`);
- comprime con Zstandard mediante `ZstdSharp.Port`;
- escribe `data/recommended-game-version.txt` cuando tiene fuente de version.

El blob **no lleva el texto ingles** (`source`): lleva su huella, `SourceFingerprint` (primeros 48
bits del SHA-256 del texto tokenizado run-aware). El patcher saca el texto de la columna del juego
y solo escribe la traduccion si la huella de esa columna entera coincide. El corpus crudo de
upstream sigue trayendo `source`; `TranslationEntry.Source` solo se puede asignar y se queda en
huella. No acortar la huella: con 32 bits el broadcast daria una traduccion equivocada cada pocos
builds. Cambiar el formato exige regenerar el blob: un blob de otro formato se rechaza al cargar.

Estado observado el 2026-12-04:

- `data/translations.dat`: ~19,5 MiB (`20418145` bytes); con `source` en texto eran ~29,9 MiB.
- `data/recommended-game-version.txt`: `2026.11.25.0000.0000`.
- remote GitHub configurado: `JadeArkadian/FFXIV-Spanish-Patcher`.
- tags publicados/locales hasta `v0.5.2`.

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

## Pipeline

`PatchPipeline.Run`:

1. carga traducciones;
2. aplica seleccion de categorias;
3. abre el backend del juego instalado;
4. agrupa por pagina EXD;
5. por pagina: corre `ManifestSeStringGate` contra el texto real de cada fila, calcula broadcast
   para duplicados y parchea;
6. aplica contamination guard/min match rate;
7. escribe staging y un `.pmp` temporal;
8. verifica siempre la integridad;
9. promueve la salida verificada de forma atomica.

Resultados esperados:

- `Ok` o `PackagedWithMisses` producen paquete usable.
- `NothingToPackage`, `Contaminated`, `ValidationFailed`, `GameDataError` y `OutputError` fallan sin
  paquete usable.
- Las filas SeString inseguras nunca abortan el build: se omiten y cuentan como omisiones.

## Tests

Usar xUnit. La suite cubre:

- EXD sintetico y regresiones de SeString;
- broadcast/alias de campos;
- pipeline y resultados;
- categorias;
- detector de rutas/version;
- carga del blob embebido;
- motor, ventana, migración y paquete del plugin.

No commitear fixtures de FFXIV reales. Si un test necesita EXD, construirlo en codigo como
`SyntheticExd`.

## Releases

Los tags validos son `vX.Y.Z` con cada numero `0..999`. El workflow:

- compila el plugin Dalamud con la misma version, pasa sus tests contra ese build y adjunta
  `FFXIVSpanishTranslationManager-X.Y.Z.zip` a la GitHub Release;
- empaqueta el instalador (`FFXIV-en-Espanol-X.Y.Z-installer.zip`), lo adjunta y lo sube a Nexus si
  existe la variable `NEXUS_FILE_ID` del repositorio;
- después commitea `dalamud/pluginmaster.json` en `main` apuntando
  a ese ZIP versionado (repo custom de Dalamud). Ese archivo lo escribe solo la release: no editarlo
  a mano salvo para revertir una publicacion.

## No hacer

- No modificar archivos originales de FFXIV ni reinyectar DATs.
- No versionar `.exd`, `.exh`, `.pmp`, dumps ni snapshots reales del juego.
- No anadir traduccion automatica sin decision humana explicita; el corpus debe estar curado/revisado.
- No convertir `vendor/` en submodule ni resync masivo.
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

El plan inicial F0-F7 esta completado y el proyecto ya esta en fase de mantenimiento/release.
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
- Penumbra solo aparece en `Migration/`, con contratos IPC v5 por nombre y sin dependencia de
  `Penumbra.Api`. Borra los mods con nuestro marcador y nunca toca otros. Esa pieza se quitara unas
  versiones despues: no ampliarla.
- Las texturas se descargan en segundo plano y solo las de categorias activas. La carga del plugin
  nunca espera a la red.
- Cada etapa requiere tests, smoke humano y nueva aprobacion antes de su commit.
- `docs/PLUGIN.md` describe el comportamiento visible: actualizarlo cuando cambie.
- Código del plugin legible sin saber español: nombres, comentarios, logs, excepciones y diagnóstico
  en inglés. Todo texto que ve el usuario va en `Resources/Strings.resx` (castellano neutro, claves
  en inglés) y se formatea con `Loc.Format`; nunca literales en castellano en el código.
