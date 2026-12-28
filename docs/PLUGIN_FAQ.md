# Preguntas frecuentes del plugin

Dudas habituales sobre **FFXIV en Español**, el plugin de Dalamud. Cómo instalarlo
y usarlo está en [`PLUGIN.md`](PLUGIN.md).

## Sobre el plugin

### ¿Necesito Penumbra?

No. Desde la v0.7.5 el plugin traduce el juego por sí solo, en memoria. Solo necesitas XIVLauncher
con Dalamud. Si usas Penumbra para otros mods, puedes seguir usándolo.

### ¿Y el patcher, el programa de escritorio?

Ya no hace falta y no se publican versiones nuevas a partir de la v0.7.5. El plugin hace lo mismo
sin generar ni importar ningún archivo. Si tienes el patcher descargado, puedes borrar su carpeta.

### Ya tengo la traducción instalada como mod de Penumbra. ¿Tengo que quitarla?

No. La primera vez que carga, el plugin borra él mismo el mod antiguo (el que generaban el plugin o
el patcher desde la v0.5.0) y conserva tus categorías. Solo toca los mods con su marca. Luego pide
**reiniciar el juego una vez**.

Los paquetes de la v0.4 o anteriores, o un `.pmp` de otra fuente, no llevan esa marca. El plugin no
los toca y muestra **Hay otra traducción cargada**. Quítalos tú en Penumbra y reinicia el juego.

### ¿En qué idioma tengo que tener el juego?

En inglés: es el idioma soportado. En francés, alemán o japonés también funciona, pero sin soporte
oficial: algunos textos pueden quedarse en el idioma del juego aunque estén traducidos. En
cualquier caso, la tecla del original te devuelve al idioma del juego.

### ¿Modifica los archivos del juego?

No. El plugin lee los datos que necesita de tu instalación y cambia los textos en memoria mientras
juegas. Los archivos originales no se tocan, así que no hay nada que reparar ni restaurar si decides
dejar de usarlo.

## Ver el original

### ¿Cómo veo un texto en el idioma del juego?

Mantén **Ctrl derecho**. Al soltarlo vuelve el castellano. Puedes elegir otra tecla, o que cada
pulsación cambie de idioma, en la pestaña **Ver el original** de la ventana.

### ¿Qué no cambia con la tecla?

- El chat que ya está escrito.
- Lo que el juego inserta dentro de un texto más largo, como el nombre de un objeto en una frase. A
  veces se queda en el idioma que estaba activo cuando el juego montó la frase.
- Un nombre que hayas elegido tú y coincida con un texto del juego, como un conjunto de equipo
  llamado «Dark Knight». Si estaba en pantalla al activar la traducción o al cambiar una categoría, puede
  verse traducido hasta que vuelvas a abrir esa ventana. El nombre guardado no cambia.
- Algunos textos que ya estaban en pantalla antes de activar el plugin. Se arreglan al volver a abrir
  la ventana o al cambiar de zona.

## Actualizaciones

### ¿Cómo me llegan las traducciones nuevas?

Van dentro del plugin, así que llegan con cada versión nueva de este. Dalamud la instala como la de
cualquier otro plugin, y los textos nuevos se preparan solos.

Si Dalamud no lo actualiza por la razón que sea, el plugin te avisa al arrancar y en su ventana, con
un botón que abre las actualizaciones de `/xlplugins`.

### ¿Qué pasa si no actualizo el plugin?

Sigue funcionando con la versión que tengas, pero con sus traducciones antiguas. Tras un parche de
FFXIV, una versión antigua también puede perder parte de la traducción hasta que actualices.

### ¿Qué pasa cuando sale un parche de FFXIV?

Primero hay que esperar a que Dalamud se actualice, como con cualquier plugin. Después, el plugin
vuelve a preparar los textos para la versión nueva del juego y deja sin traducir lo que haya
cambiado.

Si el parche ha cambiado el código del juego del que depende el plugin, verás **Esperando
actualización**: el juego sigue en su idioma, sin riesgo, hasta la siguiente versión del plugin.

Con una expansión como Evercold, lo normal es que Dalamud marque la versión antigua del plugin como
desactualizada y no la cargue hasta que salga una nueva.

## Rendimiento

### ¿Por qué tarda la primera vez?

Porque prepara los textos a partir de tu instalación del juego. Suele tardar menos de un minuto y
puedes seguir jugando mientras tanto. Solo lo repite cuando cambia el plugin o el juego.

### ¿Tengo que reiniciar el juego?

Solo una vez, si venías del mod de Penumbra. Instalar el plugin, cambiar una categoría o apagar la
traducción se aplica sin reiniciar.

### ¿Afecta al rendimiento mientras juego?

No deberías notarlo. El plugin trabaja cuando el juego carga un texto, no en cada fotograma, y
cambiar de idioma con la tecla tarda unos milisegundos.

## Categorías y texturas

### ¿Puedo traducir solo una parte del juego?

Sí. Las categorías de las pestañas **Textos** y **Texturas** se activan y desactivan por separado, y
el cambio se ve al instante.

### ¿Qué son las texturas traducidas?

Los rótulos que el juego dibuja como imagen: el nombre de la zona o de la mazmorra al entrar,
«Quest Accepted» y similares. Son opcionales y están apagadas por defecto. Se activan por categorías
en la pestaña **Texturas**.

### ¿Cuánto ocupan las texturas y cuándo se descargan?

No vienen con el plugin. Al activar una categoría se descargan en segundo plano solo las suyas, y en
cada arranque lo que falte o haya cambiado. Solo se descarga el tamaño que usa tu interfaz: con todas
las categorías y la interfaz en alta resolución, unos 130 MB. La pestaña muestra el progreso y lo que
ocupan en disco.

### ¿Cómo quito las texturas?

Apaga sus categorías: vuelven las imágenes originales al momento, sin borrar nada. Para recuperar el
espacio, pulsa **Vaciar** con todas las categorías apagadas. Si queda alguna activa, se vuelve a
descargar.

## Problemas en el juego

### ¿Por qué el juego sigue en inglés?

Los pasos están en [El juego no se traduce](PLUGIN.md#el-juego-no-se-traduce). Si solo son algunos
textos, puede que el juego los cambiara en un parche reciente. Cuéntanoslo en el
[formulario](https://tally.so/r/1ARKzp).

### He visto errores de traducción, textos solapados o mezcla de idiomas. ¿Cómo aviso?

La traducción se sigue revisando y puede tener errores o textos mal colocados. Pulsa **Reportar
errata** en la ventana del plugin o usa este formulario:

<https://tally.so/r/1ARKzp>

Una captura y el lugar exacto donde aparece el texto (zona, misión, NPC, objeto o menú) ayudan
mucho.

### ¿Qué hago si el juego se cierra?

1. Actualiza el plugin desde `/xlplugins`.
2. Si sigue pasando, desmarca **Traducir el juego** y comprueba si el cierre desaparece.
3. Avísanos desde el [formulario](https://tally.so/r/1ARKzp) con el texto de **Copiar diagnóstico**,
   cuándo ocurre y qué estabas haciendo.

Si se cierra nada más arrancar y no llegas a abrir la ventana del plugin, elige **Restart without custom
repository plugins** en la ventana de error de Dalamud. El juego arranca sin los plugins de repositorios
externos, y puedes desactivar este en `/xlplugins`.

### ¿Por qué mis macros han dejado de funcionar?

Pasa cuando una macro invoca acciones por su nombre en inglés: con la traducción activa, esos
nombres están en castellano y el juego ya no los encuentra.

Tienes dos soluciones:

- Escribir en tus macros los nombres de las acciones en castellano.
- Apagar la categoría **Acciones** en la pestaña **Textos**. Las acciones, rasgos y estados vuelven a
  verse en inglés.

## Desinstalar

### ¿Cómo quito la traducción del todo?

Desinstala el plugin desde `/xlplugins`. El juego vuelve a su idioma al momento.

### Solo quiero volver al inglés un rato

Mantén la tecla del original, o desmarca **Traducir el juego** en la ventana del plugin. Las dos
cosas se aplican al instante.

## ¿Es seguro usarlo?

El plugin no modifica los archivos originales del juego ni redistribuye archivos de Square Enix. Es
un proyecto no oficial, sin afiliación con Square Enix, y usar Dalamud y plugins en FFXIV queda bajo
tu responsabilidad. El aviso legal completo está en [`NOTICE.md`](../NOTICE.md).
