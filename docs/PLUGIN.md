# FFXIV en Español — plugin de Dalamud

Guía de uso y soporte del plugin. Las dudas habituales están en [`PLUGIN_FAQ.md`](PLUGIN_FAQ.md).

## Qué hace

El plugin traduce el juego al castellano en memoria, mientras juegas. No instala ningún mod ni
modifica ningún archivo del juego.

- La primera vez, y después de cada actualización del juego o del plugin, prepara sus textos a
  partir de tu instalación de FFXIV. Suele tardar menos de un minuto y no hace falta reiniciar: el
  juego pasa al castellano en cuanto termina.
- Las traducciones van dentro del plugin: no se descargan mientras juegas. Solo se conecta para saber
  si hay una versión nueva y, si activas texturas, para descargarlas.
- Mantén una tecla (Ctrl derecho, por defecto) para ver el texto original en el idioma del juego.

## Requisitos

- Final Fantasy XIV iniciado con XIVLauncher y Dalamud (en Linux, XIVLauncher.Core).

## Instalación

Con el instalador: descarga el ZIP que acaba en `-installer.zip` de la
[última versión](https://github.com/JadeArkadian/FFXIV-Spanish-Patcher/releases/latest), extráelo y abre el archivo de tu sistema. Dentro hay un `LEEME.txt` con los pasos.

A mano, dentro del juego:

1. En el juego, escribe `/xlsettings` y abre la pestaña **Experimental**.
2. En **Custom Plugin Repositories**, pega esta dirección, pulsa **+** y guarda:

   ```text
   https://raw.githubusercontent.com/JadeArkadian/FFXIV-Spanish-Patcher/main/dalamud/pluginmaster.json
   ```

3. Escribe `/xlplugins`, busca **FFXIV en Español** y pulsa **Install**.
4. Espera a que termine **Preparando textos**. Puedes seguir jugando mientras tanto, sin traducir.

### Si ya usabas el mod de Penumbra

No tienes que hacer nada. Al cargar, el plugin borra de Penumbra el mod **FFXIV en Español** que
generaban las versiones anteriores (el plugin o el patcher) y conserva las categorías que tenías
apagadas. Si usabas las texturas en el plugin, quedan activas sus cinco categorías, salvo que tuvieras
apagada la casilla **Texturas**. Solo toca los mods que llevan su marca, así que tus otros mods no
cambian. Si Penumbra arranca después que el plugin, lo hace en cuanto Penumbra esté listo.

Después aparece **Reinicia el juego una vez**: el mod antiguo sigue en memoria hasta entonces, y la
tecla no muestra el original en todo. Tras reiniciar ya no hace falta Penumbra para la traducción.

Si tienes otro mod de traducción que no es de este plugin (por ejemplo, un `.pmp` de otra fuente),
el estado indica **Hay otra traducción cargada**: el juego se ve en castellano, pero la tecla no
puede mostrar el original. Quítalo o desactívalo en Penumbra y reinicia el juego.

## La ventana

Se abre con `/ffxives` o desde el botón de ajustes del plugin en `/xlplugins`.

### Estado

La tarjeta superior resume la situación:

| Estado | Significado | Qué hacer |
| --- | --- | --- |
| Preparando textos | Generando los textos tras instalar o actualizar. El juego sigue sin traducir | Esperar |
| Traducción activa | El juego está en castellano | Nada |
| Traducción desactivada | Has apagado la traducción | Marcar **Traducir el juego** |
| Hay otra traducción cargada | Un mod de traducción de Penumbra que no es de este plugin sigue activo | Quitarlo en Penumbra y reiniciar |
| Reinicia el juego una vez | Se ha quitado el mod antiguo y aún está en memoria | Reiniciar el juego |
| Esperando actualización | El juego se ha actualizado y el plugin aún no está preparado para esa versión | Nada: sigue sin traducir, sin riesgo, hasta que se actualice el plugin |
| No se pudieron preparar los textos | Falló la preparación, por ejemplo porque el disco está lleno. El motivo exacto está en el diagnóstico | **Reintentar** |

La casilla **Traducir el juego** enciende o apaga la traducción al instante, sin reiniciar.

### Ver el original

- La tecla: **Ctrl derecho** por defecto. También **Ctrl**, **Mayús** y **Alt** de los dos lados,
  **Insert**, **Supr**, **Inicio**, **Fin**, **Re Pág**, **Av Pág**, **Bloq Despl**, **Pausa** y de
  **F1** a **F12**. El juego también recibe la pulsación: elige una que no uses para otra cosa.
- **Mantener pulsada**: el original se ve mientras la mantienes.
- **Pulsar para alternar**: cada pulsación cambia de idioma.
- **Indicador ES/EN en la barra del juego**: muestra el idioma (EN, FR, DE o JA según el juego) en la barra de información del
  servidor. Al pulsarlo cambia de idioma, como la tecla. Si después mantienes la tecla, ves el otro.

Cambian los textos de las ventanas, los nombres y títulos sobre los personajes, los tooltips y las
texturas. Lo que no cambia está en la
[FAQ](PLUGIN_FAQ.md#qué-no-cambia-con-la-tecla).

En algunas ventanas, como la del escuadrón, el plugin recoloca los textos para que quepa el castellano.
La tecla no deshace ese cambio: la ventana se ve igual en los dos idiomas.

La tecla no hace nada mientras escribes en el chat o en una ventana, ni con el juego en segundo
plano.

### Textos

Nueve casillas deciden qué partes del juego se traducen, cada una con el número de líneas que
incluye:

- Misiones
- Lugares y duties
- PNJ y enemigos
- Clases y jobs
- Acciones
- Objetos
- Monturas y colecciones
- Logros
- Interfaz

Los cambios se aplican al instante, sin reiniciar. Pasa el cursor sobre una categoría para ver qué
contenido incluye.

### Texturas

Los rótulos que el juego dibuja como imagen también tienen versión en castellano. Vienen apagados y
se activan por categorías, en la pestaña **Texturas**:

- Rótulos de sistema
- Lugares y duties
- Títulos de jefe
- Vídeos y versos
- Otros

Al activar una categoría, el plugin descarga en segundo plano solo las texturas de esa categoría y
muestra el progreso. Puedes seguir jugando mientras tanto. Cada textura se ve en castellano la
próxima vez que el juego la carga, por ejemplo al volver a abrir la ventana o al cambiar de zona. En
cada arranque descarga lo que falte, se haya dañado o haya cambiado en las categorías activas.

Cada rótulo se publica en dos tamaños y el juego solo usa uno, según la resolución de la interfaz que
tengas en su configuración. El plugin descarga solo ese. Si la cambias, descarga las del otro tamaño la
próxima vez que inicies el juego.

Apagar una categoría devuelve las imágenes originales al momento sin borrar nada. La tecla del
original también cambia las texturas. **Vaciar** borra todo lo descargado, deja las originales y
vuelve a descargar las categorías que sigan activas.

Si un parche cambia la imagen original de una textura, esa se queda en su idioma original hasta que
se publique una nueva.

### Aviso de versión nueva

Al arrancar, el plugin consulta su repositorio en GitHub. Si hay una versión más reciente
que la instalada, muestra una notificación que no desaparece hasta que la pulses o la cierres y,
mientras no actualices, un aviso en la parte superior de la ventana con el botón **Actualizar
plugin**. Tanto la notificación como el botón abren las actualizaciones de `/xlplugins`.

El plugin no se actualiza solo: sigue funcionando con la versión que tengas, pero con sus
traducciones antiguas. Si la consulta falla (sin conexión, por ejemplo) no muestra nada. Las
compilaciones de desarrollo no hacen esta consulta.

### Compatibilidad

Cada versión del plugin se prepara para una versión concreta de FFXIV. Bajo las pestañas se ven la
versión del plugin y la del juego instalado, y también la recomendada si no coinciden.

Si no coinciden —lo habitual justo después de un parche del juego— el plugin prepara los textos en
modo *best effort*, omitiendo lo que ya no encaje. Si además no reconoce el código del juego,
muestra **Esperando actualización** y deja el juego sin traducir. La cobertura completa vuelve con la
siguiente versión del plugin. Los detalles de qué se omite están en
[`COMPATIBILITY.md`](COMPATIBILITY.md).

### Botones inferiores

- **Hitos de traducción**: historial de lo que se ha traducido en cada versión.
- **Historial de sesión**: los cambios de estado desde que arrancaste el juego.
- **Aviso legal**.
- **Copiar diagnóstico**: copia al portapapeles un resumen técnico para adjuntarlo a una incidencia.
- **Reportar errata**: ver [Avisar de una errata](#avisar-de-una-errata).

## Actualizar y desinstalar

- **Actualizar**: instala la nueva versión desde `/xlplugins`. En el siguiente arranque el plugin
  vuelve a preparar sus textos por sí solo.
- **Desactivar la traducción sin desinstalar**: desmarca **Traducir el juego**.
- **Desinstalar el plugin**: quítalo desde `/xlplugins`. El juego vuelve a su idioma al momento.

## Solución de problemas

Las macros, los cierres del juego y los errores de traducción están en
[`PLUGIN_FAQ.md`](PLUGIN_FAQ.md#problemas-en-el-juego).

### El juego no se traduce

1. Comprueba que el estado es **Traducción activa**. Si es otro, la tabla de [Estado](#estado) dice
   qué hacer.
2. Comprueba que las categorías que esperas están marcadas.
3. Comprueba que no estás manteniendo la tecla del original, ni la tienes alternada con el
   indicador.

Algunos textos siguen en el idioma del juego porque todavía no están traducidos. El avance está en el
[`README.md`](../README.md).

### Otros errores

Pulsa **Copiar diagnóstico** y envíalo junto con una descripción desde este formulario:

<https://tally.so/r/1ARKzp>

### Avisar de una errata

Pulsa **Reportar errata** al pie de la ventana o escribe `/ffxives reportar` en el chat. Se abre el
formulario en tu navegador con la versión del plugin, la versión del juego y el número de la zona en
la que estás ya rellenados. No se envía nada hasta que pulses enviar en el formulario.

## Seguridad y límites

- El plugin no modifica los archivos originales del juego ni redistribuye archivos de Square Enix.
- Proyecto no oficial, sin afiliación con Square Enix.
- Usar Dalamud y plugins en FFXIV queda bajo tu responsabilidad.

El aviso legal completo está en [`NOTICE.md`](../NOTICE.md).
