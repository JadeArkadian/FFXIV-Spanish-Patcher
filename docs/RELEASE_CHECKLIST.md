# Checklist de release

## Preparación

- [ ] Trabajar en la rama de la versión, creada desde la base acordada.
- [ ] Confirmar que `git status` no contiene cambios ajenos.
- [ ] Ejecutar `git lfs pull` y comprobar que `data/translations.dat` no es un puntero LFS.
- [ ] Regenerar el blob y la versión recomendada cuando corresponda.
- [ ] Actualizar `data/translation-milestones.md`.
- [ ] Sincronizar la tabla completa del README con `FFXIV-Spanish/Remaining_EXD.md`.
- [ ] Actualizar `CHANGELOG.md`, con un resumen de unas cinco líneas justo debajo de `## vX.Y.Z`: es lo
  que se ve en `/xlplugins`.

## Dependencias

- [ ] Revisar paquetes directos y mantener solo versiones compatibles.
- [ ] Ejecutar `dotnet restore`.
- [ ] Comprobar que la auditoría NuGet no informa de vulnerabilidades conocidas.
- [ ] Mantener acciones de GitHub fijadas por SHA con versión legible en comentario.

## Validación automática

```bash
dotnet restore
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
git diff --check
```

- [ ] Cero errores.
- [ ] Cero avisos de compilación.
- [ ] Tests de pipeline, Markdown y plugin pasan.
- [ ] El escenario de versión deliberadamente antigua pasa.
- [ ] Un fallo de integridad conserva una salida anterior.

## Plugin de Dalamud

Antes del tag, con el ZIP de Release:

- [ ] Test de firmas y formas de memoria contra el juego instalado:
  `FFXIV_GAME_DIR=<ruta>/game dotnet test -c Release --no-build`. Ningún test omitido.
- [ ] Fallos provocados con la build Debug: un nombre por arranque en `faults.txt`, en la carpeta de
  configuración del plugin. El juego sigue en inglés, o pierde solo esa parte, sin cerrarse y con el
  motivo en el diagnóstico. Nombres:
  - `table StoreRow`, `ring StoreRow`, `ExcelRow.Clear`, `AllocatorLoad`, `LabelCall`: no se traduce
    nada (**Esperando actualización**).
  - `TableLayout`, `SheetListLayout`: se traduce lo que se carga después.
  - `macro formatting`, `object name`, `titles`, `tooltips`: solo falla la tecla en esa parte.
- [ ] Guardián: cerrar el juego a la fuerza dos veces seguidas en los primeros 15 segundos. La
  siguiente sesión arranca con **Desactivada por precaución**, y **Activar de nuevo** funciona.
- [ ] Primera instalación: bienvenida, **Preparando textos** y castellano sin reiniciar.
- [ ] Tecla: diálogos con nombres insertados, placas, títulos de jugador, tooltips de objetos y de
  acciones, texturas. Mantener y alternar.
- [ ] Categorías de textos y texturas: el cambio se ve al instante.
- [ ] Texturas: descarga con progreso, **Vaciar**, y sin red.
- [ ] Desactivar y desinstalar con el juego abierto: vuelve al idioma del juego sin cierres.
- [ ] Todo lo anterior en **Windows nativo** y en **Linux (Wine)**.
- [ ] Una sesión de 3 horas sin cierres, con cambios de zona.

Instalador de Nexus, con el ZIP de `package-installer.sh`:

- [ ] En **Windows nativo** y en **Linux**, sin el plugin instalado: doble clic, mensaje final y el
  plugin arranca al abrir el juego.
- [ ] Con una versión anterior instalada, la reemplaza y conserva las opciones.
- [ ] Con el juego abierto pide cerrarlo y no cambia nada.

Ensayo de actualización, el camino real de quien ya lo usa:

- [ ] Instalar la versión publicada desde el repositorio real, con categorías cambiadas y texturas
  activadas. Para llegar a la v0.7.5, partir de una versión con mod de Penumbra.
- [ ] Generar el ZIP y el `pluginmaster.json` con los scripts de la release (`package-plugin.sh` y
  `write-pluginmaster.sh`, en `.github/scripts/release/`), en una copia del repositorio si el juego
  tiene cargado el plugin de desarrollo. En el `pluginmaster.json` de ensayo, cambiar los tres enlaces
  de descarga a `http://127.0.0.1:8000/` y el nombre del ZIP. Servir la carpeta con
  `python3 -m http.server 8000 --bind 127.0.0.1`.
- [ ] En `/xlsettings`, cambiar la URL del repositorio por la local y actualizar desde `/xlplugins`.
- [ ] El mod antiguo desaparece, las categorías se conservan y pide un solo reinicio. Después no
  queda inglés que no estuviera antes.
- [ ] Restaurar la URL del repositorio.

Después del tag:

- [ ] El instalador está en la release y en Nexus. La primera vez se crea el archivo a mano en Nexus y se
  guarda su identificador en la variable `NEXUS_FILE_ID` del repositorio de GitHub.
- [ ] La release incluye `FFXIVSpanishTranslationManager-X.Y.Z.zip` y su `.sha256`.
- [ ] `dalamud/pluginmaster.json` en `main` apunta a ese ZIP y declara la versión `X.Y.Z.0`.
- [ ] Instalar desde el repositorio personalizado en `/xlplugins` funciona en una instalación limpia.
- [ ] Con la versión anterior instalada, el plugin avisa de la nueva al arrancar y en su ventana.

## Cierre

- [ ] Revisar `README.md`, `docs/DESIGN.md`, `docs/PLUGIN.md`, `docs/PLUGIN_FAQ.md`,
  `docs/COMPATIBILITY.md`, `docs/TRANSLATION_MILESTONES.md`,
  `CONTRIBUTING.md`, `NOTICE.md` y `AGENTS.md`.
- [ ] Obtener aprobación explícita de la versión.
- [ ] Crear el commit/tag final y verificar los assets publicados.
