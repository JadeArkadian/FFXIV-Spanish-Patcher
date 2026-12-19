# Notas para agentes IA

Usa siempre `/caveman full` (coincide con el hook global de SessionStart). Habla en español;
los `.md` de documentación pueden ir en español.

## Que es esto

**FFXIVSpanish Patcher** es una app de escritorio para generar un mod `.pmp` de Penumbra con la
traduccion al castellano de Final Fantasy XIV. Desde v0.6.0 el repo incluye tambien un **plugin de
Dalamud** (FFXIV Spanish Translation Manager) que genera el mismo mod dentro del juego, lo instala
en Penumbra y lo mantiene al dia.

Landing page publica del proyecto: <https://ffxivspanish.carrd.co/>. Se usa como `Website` en el
`meta.json` del `.pmp` generado.

La app:

1. Detecta o pide la ruta de una instalacion local de FFXIV.
2. Lee la version instalada del juego desde `ffxivgame.ver`.
3. Extrae solo las paginas `.exd` necesarias via Lumina; no dumpea el juego entero.
4. Aplica traducciones embebidas en el ejecutable.
5. Filtra/omite por defecto filas SeString inseguras y sigue empaquetando el resto.
6. Genera un `.pmp` instalable en Penumbra.

No modifica DATs ni otros archivos originales del juego. No versionar ni redistribuir bytes de
Square Enix (`.exd`, `.exh`, `.pmp`, dumps, snapshots reales).

La GUI es **.NET 10 + Avalonia UI (MVVM)**. La app es un shell fino; la logica de extraccion,
parcheo binario EXD, SeString y empaquetado vive en `src/FFXIVSpanishPatcher.Pipeline` y en codigo
vendorizado propio bajo `vendor/`.

## Estructura actual

- `src/FFXIVSpanishPatcher.App` - GUI Avalonia, MVVM, tema oscuro, iconos, update-check de GitHub
  Releases, version recomendada embebida y recursos `translations.dat`.
- `src/FFXIVSpanishPatcher.Pipeline` - orquestacion `load -> extract -> SeString gate -> patch ->
  package -> verify`, detector de ruta/version del juego, categorias, integridad y eventos
  `IProgress<PipelineEvent>`. Tambien el manifiesto, la cache y la descarga de texturas
  (`TextureManifest`, `TextureCache`, `TextureDownloader`).
- `src/FFXIVSpanishPatcher.Plugin` - plugin Dalamud v0.6.0; reutiliza Pipeline, lee EXH/EXD desde
  `IDataManager.GameData`, consume de forma degradable la API pública IPC v5 de Penumbra, instala
  árboles v4 de forma transaccional, regenera cuando cambia el fingerprint y sincroniza en ambos
  sentidos activación y categorías de Base/Default. `Plugin.cs` es solo el punto de entrada: la
  orquestación vive en `TranslationManagerSession`, la ventana ImGui en `TranslationManagerWindow`
  y las notificaciones en `TranslationManagerNotifications`.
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
- `data/translation-milestones.md` - historial Markdown embebido que muestra la GUI.
- `data/translations/jsonl/` - corpus crudo local, git-ignored; no se versiona.
- `tests/FFXIVSpanishPatcher.Tests` - tests de pipeline, EXD sintetico, categorias, detector, SeString
  y packaging.
- `tests/FFXIVSpanishPatcher.App.Tests` - tests headless de GUI/blob/viewmodel.
- `tests/FFXIVSpanishPatcher.Plugin.Tests` - carga/cancelación, ZIP Dalamud, configuración, estado
  y contratos IPC de Penumbra con fakes.
- `.github/workflows/ci.yml` - build + test en `main` y PR; ejecuta tambien los scripts de
  empaquetado del plugin y deja su ZIP como artifact.
- `.github/workflows/release.yml` - tags `vX.Y.Z` publican zips self-contained para `win-x64`,
  `linux-x64` y `osx-arm64`.
- `build/macos/Info.plist` - metadatos del bundle `.app`.
- `dalamud/` - repo custom de Dalamud: `README.md` y el `pluginmaster.json` que escribe la release.
- `docs/DESIGN.md` - diseno historico/arquitectura, incluida la del plugin.
- `docs/PLUGIN.md` - guia de usuario y soporte del plugin.
- `docs/PATCHER_FAQ.md` - preguntas frecuentes del patcher; su seccion "Problemas en el juego"
  (ingles, cierres, macros) vale tambien para el plugin. El README solo lo enlaza.
- `docs/PLUGIN_FAQ.md` - preguntas frecuentes propias del plugin (por que Penumbra, patcher vs
  plugin, actualizaciones, desinstalar). Misma estructura que `docs/PATCHER_FAQ.md`: mantenerlos
  parejos.
- `README.md`, `CONTRIBUTING.md`, `AI_USAGE.md`, `NOTICE.md` - docs publicas/legal/uso.

## `vendor/`: codigo propio

`vendor/` se sembro copiando partes de upstream **FFXIV-Spanish**, pero ahora es codigo mantenido en
este repo. Se puede editar. No hay resync automatico seguro.

No recrear `sync-vendor.ps1` ni sobrescribir `vendor/` desde upstream: destruiria divergencias ya
intencionales (modelo recortado, `gold`, SeString gate, packaging, codigo muerto eliminado, etc.).
Si hace falta una mejora upstream, portarla a mano y probarla aqui.

La procedencia historica vive en `vendor/VENDORED.md`.

## Decisiones cerradas

1. GUI = **.NET 10 + Avalonia UI**, no WPF.
2. Distribucion = ejecutables self-contained single-file por RID; no instalador obligatorio.
3. Traducciones = blob Zstandard embebido en el ejecutable single-file en todas las plataformas.
   `ExternalTranslations` queda solo como opcion diagnostica/local. Actualizar traducciones implica
   regenerar blob y publicar nueva release.
4. Datos del juego = extraccion lean desde la instalacion del usuario. No redistribuir archivos de FFXIV.
5. Corpus empaquetable = `status in {approved, gold}` + `target` no vacio + `sourceKey` util.
6. SeString = validar compatibilidad. Las filas incompatibles se omiten con warning y el resto se
   empaqueta; no existe opcion para forzarlas.
7. Categorias avanzadas = hibridas: catalogo/labels/tooltips curados en app, contadores y enablement
   derivados del manifest embebido.
8. Tests de integracion = EXD sintetico generado en codigo. Nunca depender del juego instalado en CI.
9. Texturas = opcionales, apagadas por defecto y nunca embebidas. Se descargan por raw desde la
   rama `main` de `FFXIV-Spanish-Textures` a una cache local; solo lo que falta o ha cambiado.
   Marcar la casilla no descarga en el patcher: se descarga al generar. En el plugin se descarga al
   regenerar y, con la automatica activada, tambien en segundo plano sin regenerar. Una textura cuya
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

# Publicar un ejecutable self-contained single-file (Windows y Linux)
```bash
dotnet publish src/FFXIVSpanishPatcher.App/FFXIVSpanishPatcher.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

```bash
dotnet publish src/FFXIVSpanishPatcher.App/FFXIVSpanishPatcher.App.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

El proyecto usa `global.json` con SDK `11.0.100` fijado mediante `rollForward: disable`. No se
versionan `packages.lock.json`; CI y releases usan restore normal.

La app publica con trimming activado (`PublishTrimmed=true`, `TrimMode=full`) y rootea `Lumina` /
`Lumina.Excel` para conservar metadatos usados por reflexion. No quitar esos roots sin validar un
publish real.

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

## GUI

La GUI debe seguir siendo una herramienta directa, no landing page:

- selector/deteccion de ruta FFXIV;
- aviso de version recomendada vs instalada;
- confirmacion y best effort auditable cuando las versiones difieren;
- categorias con contadores reales;
- al menos una categoria obligatoria;
- consola streaming grande, coloreada y multiseleccionable;
- historial de hitos desde `data/translation-milestones.md`;
- deteccion silenciosa de Dalamud/Penumbra y correccion opcional del ajuste de carga;
- invitacion al plugin: un boton destacado que, tras confirmar, añade el repo custom a Dalamud,
  descarga el ZIP del plugin de las releases del propio repo y lo deja en `installedPlugins`; se
  oculta si no hay Dalamud, no se puede escribir su config, o el repo o el plugin ya estan;
- abrir carpeta/salida;
- comprobacion de nueva version via GitHub Releases;
- textos orientados a usuario final en castellano.

Evitar meter logica de parcheo en ViewModels: la GUI construye `PatchRequest` y consume eventos del
pipeline.

## Tests

Usar xUnit. La suite cubre:

- EXD sintetico y regresiones de SeString;
- broadcast/alias de campos;
- pipeline y resultados;
- categorias;
- detector de rutas/version;
- carga del blob embebido;
- smoke/headless de Avalonia.

No commitear fixtures de FFXIV reales. Si un test necesita EXD, construirlo en codigo como
`SyntheticExd`.

## Releases

Los tags validos son `vX.Y.Z` con cada numero `0..999` y deben apuntar a un commit que ya este en
`main`: la release rechaza cualquier otro. El workflow:

- pasa la suite completa (`dotnet test` de toda la solucion) antes de publicar nada;
- publica `win-x64` nativamente desde Windows y `linux-x64` desde Ubuntu;
- publica `osx-arm64` desde macOS;
- monta `.app` en macOS, incluye `icon.icns` y firma ad-hoc;
- compila el plugin Dalamud con la misma version y pasa sus tests contra ese build;
- adjunta a la GitHub Release, de una vez y solo cuando todo lo anterior ha ido bien, los zips del
  patcher y `FFXIVSpanishTranslationManager-X.Y.Z.zip`;
- sube Linux y macOS a Nexus Mods despues de la release de GitHub;
- cuando todos los assets estan adjuntos, commitea `dalamud/pluginmaster.json` en `main` apuntando
  a ese ZIP versionado (repo custom de Dalamud). Ese archivo lo escribe solo la release: no editarlo
  a mano salvo para revertir una publicacion;
- inyecta version, `RepositorySlug` y URLs de latest release en assembly metadata.

Permisos: por defecto todo el workflow tiene token de solo lectura y los checkouts no guardan
credenciales. Solo escriben los jobs `release` (adjunta artifacts) y `pluginmaster` (commitea), y
ninguno compila ni ejecuta tests. No dar `contents: write` a un job que compile, teste o empaquete.

Dalamud de referencia: `.github/scripts/ci/setup-dalamud.sh` lo fija a un commit de
`goatcorp/dalamud-distrib` y comprueba el hash del zip; el script explica como mover el pin.
`check-dalamud-pin.sh` avisa en CI si va por detras y falla si Dalamud cambia de nivel de API.
`Lumina` y `Lumina.Excel` siguen a ese Dalamud (el plugin se ejecuta contra su copia): no pasar de
sus versiones; Dependabot no las sube y `PluginPackageTests` lo comprueba.

## No hacer

- No modificar archivos originales de FFXIV ni reinyectar DATs.
- No versionar `.exd`, `.exh`, `.pmp`, dumps ni snapshots reales del juego.
- No anadir traduccion automatica sin decision humana explicita; el corpus debe estar curado/revisado.
- No convertir `vendor/` en submodule ni resync masivo.
- No quitar trimming/Lumina roots/update metadata sin probar publish.
- No cambiar el modelo de distribucion del corpus: Zstandard embebido por defecto;
  `ExternalTranslations` es solo una opcion diagnostica/local.
- No embeber texturas en el ejecutable ni en la DLL, ni versionar `.tex` o `.psd` en este repo.
- No hacer cambios legales/licencia a la ligera; revisar `LICENSE.md`, `NOTICE.md`, `CONTRIBUTING.md`
  y `AI_USAGE.md`.

## Estado actual

El plan inicial F0-F7 esta completado y el proyecto ya esta en fase de mantenimiento/release.
Pendiente normal de cada release: regenerar blob cuando cambie upstream, publicar tag y validar
manualmente contra una instalacion real de FFXIV y Penumbra en las plataformas que toque. Usar
`docs/RELEASE_CHECKLIST.md`.

## Plugin Dalamud v0.6.0

El plugin esta desarrollado. Los planes, decisiones y smoke tests de la v0.5.0 y la v0.6.0
(`docs/evolucion-v0.6.0/`) se borraron con aprobacion expresa al terminar; siguen en el historial
de git (ultimo commit que los contiene: `0470052`).

Pendiente:

- La release del plugin aun no ha corrido en GitHub.
- Prueba humana instalando desde el repo custom, solo posible tras la primera release con plugin
  (lista en `docs/RELEASE_CHECKLIST.md`).
- Vigilancia del contrato IPC de Penumbra (la antigua etapa 11), sin empezar: un comprobador
  .NET, ejecutable en local y en un workflow programado, que compare la version breaking y la
  feature minima y los nombres y firmas de los endpoints IPC usados contra los canales oficiales
  stable (estricto) y testing (aviso). Sin dependencia de `Penumbra.Api`, sin ejecutar binarios
  descargados, y con los tests ordinarios offline.

Reglas que no cambian:

- El plugin reutiliza el motor de arbol Penumbra v4; no duplicar parcheo, SeString ni verificacion.
- El ZIP no lleva las DLLs que aporta Dalamud (`Dalamud`, `Lumina`, `Lumina.Excel`).
- Sin dependencia binaria de `Penumbra.Api`: contratos IPC v5 por nombre, degradables.
- Instalacion transaccional: no llama a `DeleteMod` y conserva/restaura la version previa ante fallos.
- Administra unicamente Base/Default; no toca colecciones individuales.
- Un cambio solo de texturas nunca regenera con el juego en marcha (`TexturesPending`). Con la
  automatica activada, las texturas nuevas se descargan en segundo plano y la siguiente carga del
  plugin regenera con ellas desde la cache; la carga temprana nunca toca la red.
- Desinstalar o descargar el plugin nunca borra el mod de Penumbra.
- Cada etapa requiere tests, smoke humano y nueva aprobacion antes de su commit.
- `docs/PLUGIN.md` describe el comportamiento visible: actualizarlo cuando cambie.
