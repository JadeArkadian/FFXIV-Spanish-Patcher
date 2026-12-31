# FFXIV en Español — traducción de Final Fantasy XIV

<p align="center">
  <img src="docs/assets/logo-git.png" alt="FFXIV en español" width="360">
</p>

Traducción al español para **Final Fantasy XIV** (FF14): interfaz e historia, dentro del
juego. Proyecto no oficial y sin relación con Square Enix.

Web del proyecto: <https://ffxivspanish.carrd.co/>

<p align="center">
  <img src="docs/assets/screenshot-dialogue-bubbles.jpg" alt="Bocadillos de diálogo de Final Fantasy XIV traducidos al español" width="49%">
  <img src="docs/assets/screenshot-quest-dialogue.jpg" alt="Diálogo de misión de Final Fantasy XIV traducido al español" width="49%">
</p>

## Instalar la traducción

Necesitas Final Fantasy XIV con [XIVLauncher](https://goatcorp.github.io/) y Dalamud. No hace falta
Penumbra. El idioma soportado del juego es el inglés: en francés, alemán o japonés también traduce,
pero sin soporte oficial.

Lo más fácil es el instalador: descarga el ZIP que acaba en `-installer.zip` de la
[última versión](https://github.com/JadeArkadian/FFXIV-Spanish-Patcher/releases/latest), extráelo y abre el archivo de tu sistema (Windows, Mac, Linux o Steam Deck). También puedes hacerlo a mano:

1. En el juego, abre `/xlsettings` → **Experimental** → **Custom Plugin Repositories**, añade esta
   dirección y guarda:

   ```text
   https://raw.githubusercontent.com/JadeArkadian/FFXIV-Spanish-Patcher/main/dalamud/pluginmaster.json
   ```

2. Abre `/xlplugins`, busca **FFXIV en Español** e instálalo.

La primera vez prepara los textos, suele tardar menos de un minuto, y el juego pasa al castellano sin
reiniciar. Mantén **Ctrl derecho** para ver el texto original. Con `/ffxives` abres la ventana, donde
puedes cambiar la tecla y elegir qué se traduce.

Si ya usabas el mod de Penumbra, el plugin lo quita y conserva tus categorías. Solo tienes que
reiniciar el juego una vez.

La guía completa está en [`docs/PLUGIN.md`](docs/PLUGIN.md).

## Cómo funciona

El plugin **FFXIV en Español** lee los textos de tu propia instalación, les aplica
las traducciones que lleva dentro y los cambia en memoria mientras juegas. No modifica los archivos
originales de FFXIV y no incluye archivos del juego.

Hasta la v0.7.4 la traducción era un mod de Penumbra, que también podía generarse con un programa de
escritorio (el patcher). Desde la v0.7.5 solo existe el plugin.

## Avance del proyecto

Todas las líneas de texto del seguimiento ya están traducidas: interfaz, objetos, sistemas, misiones,
cinemáticas y conversaciones con NPC, de *A Realm Reborn* a *Dawntrail*. Los rótulos, que son
imágenes con el texto dibujado, también están completos. Sigue en curso la revisión de lo ya
traducido.

Datos del seguimiento EXD actual. El porcentaje principal mide líneas traducidas reales sobre líneas
traducibles exactas.

| Métrica | Valor | Avance |
| --- | ---: | --- |
| Avance total por líneas | 746.512/746.512 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) |
| Hojas OK | 7.021/7.021 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) |
| Líneas GOLD (revisadas por el autor) | 3.017/746.512 (0,4%) | ![0,4%](https://geps.dev/progress/0.4?barColor=d29922) |
| Rótulos traducidos (texturas) | 2.353/2.353 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) |

Una línea está en **GOLD** cuando el autor la ha leído y aprobado personalmente, una a una. El
resto está traducido y validado, pero aún sin esa revisión individual.

Los rótulos son opcionales y vienen desactivados: se activan en la pestaña **Texturas** del plugin.

El desglose por expansión agrupa misiones, cinemáticas y conversaciones con NPC. La interfaz, los
objetos, el combate, los sistemas y el contenido narrativo que abarca varias expansiones se reúnen
en **Elementos comunes**, sin contarlos de nuevo en cada expansión.

| Icono | Contenido | Líneas traducidas | Avance | GOLD |
| :---: | --- | ---: | --- | ---: |
| <img src="docs/assets/arr-icon.png" alt="A Realm Reborn" width="40"> | **A Realm Reborn** | 38.897/38.897 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) | 197 (0,5%) |
| <img src="docs/assets/hw-icon.png" alt="Heavensward" width="40"> | **Heavensward** | 25.268/25.268 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) | 0 (0,0%) |
| <img src="docs/assets/stb-icon.png" alt="Stormblood" width="40"> | **Stormblood** | 31.596/31.596 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) | 0 (0,0%) |
| <img src="docs/assets/shb-icon.png" alt="Shadowbringers" width="40"> | **Shadowbringers** | 44.094/44.094 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) | 3 (0,0%) |
| <img src="docs/assets/ew-icon.png" alt="Endwalker" width="40"> | **Endwalker** | 47.184/47.184 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) | 0 (0,0%) |
| <img src="docs/assets/dt-icon.png" alt="Dawntrail" width="40"> | **Dawntrail** | 42.553/42.553 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) | 0 (0,0%) |
| <img src="docs/assets/ec-icon.png" alt="Evercold" width="40"> | **Evercold** | — (progreso desconocido) | ![0,0%](https://geps.dev/progress/0?barColor=da3633) | — |
| — | **Elementos comunes** | 516.920/516.920 (100,0%) | ![100,0%](https://geps.dev/progress/100?barColor=2ea043) | 2.817 (0,5%) |

Evercold todavía no se ha publicado. Se muestra al 0 % hasta que exista contenido con el que medir
su progreso real.

## Preguntas frecuentes y solución de problemas

Si el juego sigue en inglés, se cierra o tus macros dejan de funcionar, la respuesta está en
[`docs/PLUGIN_FAQ.md`](docs/PLUGIN_FAQ.md).

## Qué se traduce

Puedes activar o desactivar cada bloque por separado, y el cambio se ve al instante:

- Misiones.
- Lugares y duties.
- PNJ y enemigos.
- Clases y jobs.
- Acciones.
- Objetos.
- Monturas y colecciones.
- Logros.
- Interfaz.
- Texturas (rótulos dibujados como imagen), en cinco categorías.

Algunos textos pueden seguir en inglés aunque la categoría esté marcada. Eso suele significar que el
juego cambió el dato en un parche reciente.

## Avisar de errores

Si encuentras bugs, textos mal colocados, traducciones raras o inconsistencias, puedes enviarlo aquí:

https://tally.so/r/1ARKzp

Lo más útil es incluir:

- Captura del texto.
- Zona, misión, NPC, objeto o menú donde aparece.
- Qué esperabas ver.
- Versión del juego y versión del plugin.

## Seguridad y límites

- El plugin no toca los archivos originales del juego.
- No se redistribuyen archivos de Square Enix.
- El proyecto no está afiliado a Square Enix.
- Usar plugins en FFXIV depende de herramientas externas y queda bajo tu responsabilidad.

Lee también `NOTICE.md` para los avisos legales completos. Si quieres contribuir código,
documentación o traducciones, revisa `CONTRIBUTING.md`. Las contribuciones asistidas por IA se rigen
además por `AI_USAGE.md`.

## Compilar desde código

Para desarrollo necesitas el SDK indicado en `global.json`. El plugin se compila contra los
ensamblados de Dalamud: hace falta tener XIVLauncher con Dalamud instalado o definir `DALAMUD_HOME`
con una copia de su distribución.

```bash
dotnet restore
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
```

El diseño técnico está en `docs/DESIGN.md`, la guía del plugin en `docs/PLUGIN.md`, las preguntas
frecuentes en `docs/PLUGIN_FAQ.md`, la compatibilidad entre versiones del juego en
`docs/COMPATIBILITY.md`, la edición del historial en `docs/TRANSLATION_MILESTONES.md` y la validación
de releases en `docs/RELEASE_CHECKLIST.md`.
