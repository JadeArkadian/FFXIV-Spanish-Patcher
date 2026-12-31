# Changelog

Resumen de todos los cambios relevantes del proyecto.

## v0.7.6

*Endwalker* queda revisado entero y cambian más de 16.000 textos, entre correcciones y nombres
unificados. La tecla del original funciona en más ventanas y diálogos, y se corrige un bloqueo al
arrancar el juego con las texturas activas.

### Traducción

- **Endwalker, revisado entero**: los 136 lotes del guion (47.184 líneas), frente a los 59 de la v0.7.5.
  Son 3.976 correcciones más, casi todas de fluidez.
- **El juego te habla en tu género en más sitios**: PNJ, FATE, bocadillos, leves y mensajes de los
  duties. Unos 900 textos se adaptan ahora a tu personaje.
- **Textos que seguían en inglés**: 329 repetidos, casi todos de FATE, y otros 114 de menús, gritos de
  combate, elementos del escenario y mascotas, entre otros.
- **Nombres de equipo unificados**: las series mantienen el mismo nombre en todas sus piezas, como
  «del diádoco», «de la crónica real», «de emisario lunar» o «de la Sombra Profunda».
- **Nombres de objeto más cortos**: ya no llevan el nivel de objeto, salvo tres cofres de armas que
  solo se distinguen por él. En las descripciones se abrevia como «IL».
- **Limit Break pasa a ser «Límite»**, como en *Final Fantasy VII Remake* y *Rebirth* en castellano.
- **Lugares y nombres**: Bentbranch es ahora «Ramatorcida», Galadion lleva tilde («Galadión») y los
  nombres descriptivos de los roegadyn están en castellano también en los diálogos.
- **Ordinales en castellano**: «Barrio 2.º» en lugar de «Barrio 2nd».
- **Ventanas**: la primera columna de la lista de sirvientes ya no invade la siguiente, y los
  atributos del sumergible se titulan «Prestaciones», no «Instr. musicales».

### Texturas

- **140 copias de rótulos que seguían en inglés**: 96 títulos y 44 subtítulos de vídeo que el juego
  guarda por duplicado. La categoría de vídeos incluye ya las dos copias de los subtítulos.
- Un subtítulo de vídeo, redibujado con una traducción más natural: «Viajero exhausto...».

### Plugin

- **La tecla del original cambia textos que antes se quedaban en castellano**:
  - Diálogos con guion, y cartas o textos que empiezan con el nombre de quien habla.
  - Objetos con el icono de alta calidad o de coleccionable, y los nombres que la ventana de
    intercambio acorta para que quepan.
  - Los jobs del filtro de esa ventana, el cofre de la compañía, los barrios residenciales y la
    ventana del escuadrón.
- **Los diálogos ya no se salen de su cuadro** al ver el original, tampoco los que llevan cursiva.
- **«Intransferible» ya no pisa el icono del escudo** en el tooltip de los objetos.
- **Ventana del escuadrón**: el rango y los atributos ya no se pisan, y la estrategia de cada miembro
  cabe en su sitio. El plugin recoloca los textos de la ventana en memoria, sin tocar los archivos
  del juego.
- **El juego ya no se queda sin arrancar con las texturas activas.** Ocurría en algunos arranques, al
  azar: el plugin preguntaba por la resolución de la interfaz antes de que Dalamud la tuviera lista.
- **Las texturas recién descargadas se ven en la misma sesión.** Tras activarlas por primera vez o
  pulsar **Vaciar**, la mayoría seguía en inglés hasta reiniciar el juego.
- **Descargas**: el instalador está ahora solo en GitHub, porque Nexus lo ponía en cuarentena. En Nexus
  queda el plugin, con las instrucciones para copiarlo a mano.

## v0.7.5

¡Feliz Navidad! La versión 0.7.5 trae un sinfín de cambios técnicos en el plugin y supone un
antes y un después en el proyecto: ya no necesita Penumbra. Si vienes de una versión anterior, el
plugin hace limpieza él mismo de el mod antiguo.

### Texturas traducidas

- **Ya están todos los rótulos que se traducen: 2.353/2.353 (100 %)**, frente a 2.094 en la v0.7.4:
  - **Eventos, colaboraciones y minijuegos**: las carreras de chocobos (las 15 clases, los
    circuitos, el marcador y su emblema), el Gold Saucer (los 16 carteles de las máquinas
    recreativas, los GATE, «¡CACTBOTE!» y el Cactpot), las 18 reglas y rótulos de partida de Triple
    Triad, 30 de Fall Guys, los 8 avisos de la colaboración con Final Fantasy XVI, Monster Hunter, el
    Vínculo Eterno, el santuario de la isla y el minijuego de los huevos, entre otros.
  - **Los 44 subtítulos de las cinemáticas**, en la Trump Gothic del juego, y 3 versos manuscritos.
  - **Rótulos dorados**: los 8 títulos de los episodios de Hildibrand, los 27 avisos de las series
    de incursiones, los 5 de las armas reliquia, los ataques de Manderville, «RITMO PERFECTO» y la
    exploración cósmica, entre otros.
  - Los nombres de zona y de combate que faltaban, y 9 rótulos que no tenían fila propia en el
    corpus.
- **43 rótulos de clase y job desbloqueados, rehechos sin «de»**: «Clase conjurador desbloqueada»,
  «Job monje desbloqueado».
- El total baja de 3.145 a 2.353: se quedan en inglés las capturas de los tutoriales (631) y los
  sellos de rango, porque no son rótulos (habría que rehacer las capturas con la interfaz en
  castellano). También salen del recuento los duplicados, los marcadores de desarrollo y las
  texturas sin texto que redibujar.

### Plugin

- **Traduce en memoria, sin Penumbra.** Al instalarlo prepara los textos y el juego pasa al castellano
  sin reiniciar. La casilla **Traducir el juego** lo enciende y lo apaga al instante.
- **Si venías del mod de Penumbra**, el plugin lo borra él mismo. Conserva las categorías que tenías
  apagadas y, si usabas las texturas, siguen activas. No toca tus otros mods.
- **Ver el original**: mantén Ctrl derecho, o elige otra tecla (Ctrl, Mayús, Alt, F1 a F12 y otras) y si
  se mantiene o alterna. Cambia ventanas, nombres, títulos, tooltips y texturas. Un indicador en la
  barra de información del servidor muestra el idioma y también lo cambia al pulsarlo.
- **Nueve categorías de textos** en lugar de diez: **Nombres y lugares** se divide en **Lugares y
  duties** y **PNJ y enemigos**, los objetos de evento van con **Objetos**, y el registro, con
  **Interfaz**.
- **Texturas en cinco categorías**: rótulos de sistema, lugares y duties, títulos de jefe, vídeos y
  versos, y otros. Se descargan en segundo plano al activarlas y ya no hay que regenerar nada.
- **Descarga de texturas más ligera**: solo baja el tamaño que usa tu interfaz. Con todas las
  categorías en alta resolución son unos 130 MB, frente a los casi 300 MB de la v0.7.4. Como han
  cambiado todas, se descargan de nuevo una vez.
- Si una textura descargada se daña, por ejemplo tras un apagón, se descarga de nuevo en el siguiente
  arranque.
- Si un parche cambia el código del juego del que depende el plugin, muestra **Esperando
  actualización** y el juego sigue en su idioma hasta la siguiente versión.
- La descarga de Nexus lleva el plugin y un instalador para Windows, Mac, Linux y Steam Deck.
- Con el juego en francés, alemán o japonés también traduce, aunque sin soporte oficial: puede
  quedar algún texto en el idioma del juego. La tecla del original y el indicador (EN, FR, DE o JA)
  devuelven al idioma del juego.

### Patcher

- **El programa de escritorio se retira**: la v0.7.4 es su última versión. El plugin hace lo mismo sin
  generar ni importar archivos. Si lo tienes descargado, puedes borrar su carpeta.

### Licencia

- El código fuente pasa de la licencia MIT a la **AGPL-3.0**.

### Correcciones

- **Dawntrail, revisado entero**: los 131 lotes de guiones de misión (42.567 líneas de 697 hojas),
  con 4.303 correcciones nuevas.
- **Endwalker, revisión en curso**: 59 de 136 lotes (20.507 líneas), con 3.220 correcciones.
- Entre las dos, 7.523 correcciones: 5.653 de fluidez, 574 de ortografía, 472 de coherencia, 464
  de significado, 244 de género y 116 de tipografía.
- Las PNJ que el guion trata como mujeres ya tienen el nombre en femenino.
- Los nombres de PNJ, objetos y elementos del escenario de las misiones secundarias coinciden ya
  con el guion y el glosario. Además, «Karryorzar el Bondadoso» y «leyenda viva» quedan unificados
  en todo el juego, y «lémure» recupera la tilde.

### Herramientas

- El exportador de texturas ya no se salta los rótulos cuya versión de resolución estándar el juego
  redondea a bloques de 4×4 píxeles (1200×180 da 600×92, no 600×90): la mitad del original se
  centra sobre un lienzo transparente del tamaño del juego. Afectaba a 21 rótulos de eventos.
- El exportador elige los bloques que mejor se comprimen sin que ninguno se vea peor: las texturas de
  esta versión, en los dos tamaños, ocupan 182 MB en lugar de 337. También exporta varias a la vez.

## v0.7.4

### Texturas traducidas

- **1.101 rótulos nuevos**, más que todos los publicados hasta ahora:
  - **511 rótulos dorados de Shadowbringers en adelante**: avisos de contenido accesible,
    desbloqueado o completado, reputación de las tribus aliadas, cadenas, exploración cósmica,
    satisfacción de clientes y armas reliquia, entre otros.
  - **157 rótulos de mazmorras y combates** y **51 de región** (el nombre pequeño y subrayado que
    aparece al entrar en una zona).
  - **115 títulos de jefe**: ya están los 158.
  - **Las 52 cabeceras de la creación de personaje**: razas, clanes, deidades, clases y calendario.
  - **30 versos y títulos** de las expansiones y los parches.
  - **185 rótulos de eventos, colaboraciones y minijuegos**: 96 de eventos de temporada, 28 de
    colaboraciones (FFXI, FFVII, FFXV, FFXVI, Dragon Quest, Yo-kai Watch y Fall Guys), los 35 del
    Mahjong domano y los 26 de la Sala de los Principiantes.
- **23 rótulos rehechos**: los 19 versos rojos de las expansiones, con el brillo más denso y las
  letras más planas de los originales; los 3 de cadenas, cuyo número era pequeño y cuya exclamación
  quedaba demasiado ancha y baja; y un rótulo de duty.
- Ya hay **2.094/3.145 rótulos traducidos (66,6 %)**; unos 180 MB de descarga incremental. El total
  baja de 3.169 a 3.145 al descontar las texturas que no tienen texto que redibujar.

### Correcciones

- **Textos a medio traducir**: 755 nombres de PNJ y enemigos y 277 textos de objetos, interfaz y
  misiones conservaban palabras en inglés; ya están enteros en castellano.
- Las criaturas que aún tenían nombre inglés en descripciones y cartas usan ya su nombre en
  castellano.
- Los libros, retratos, canciones y cartas que se citan en las descripciones de objetos llevan ya
  el mismo nombre que el objeto traducido.
- Los nombres de las aetheritas que se desviaban (15 líneas) siguen ya la forma canónica.
- Los PNJ koyin ya no salen con «Red» y «Blue» en inglés.
- 15 PNJ dejan de mostrar un título que no tienen en el juego en inglés.

### Traducción

- **343 nombres de PNJ y enemigos** que se habían quedado sin traducir.
- **21 títulos de canciones del orquestrión**, pendientes desde el parche 2026.07.16.
- **8 nombres de jobs fantasma**.
- Avance global: **746.461/746.461 líneas (100 %)** (+355) y **7.021/7.021 hojas OK**.

## v0.7.3

### Texturas traducidas

- **284 rótulos de sistema nuevos**:
  - más avisos de contenido accesible, desbloqueado o completado: leves, corrientes aethéreas,
    incursiones, Frontline y entregas personalizadas;
  - subidas de nivel y de rango, grandes compañías y reputación y misiones de las tribus aliadas;
  - pasos de las armas reliquia, minijuegos, puzles y JcJ;
  - los versos rojos de las expansiones.
- **79 rótulos dorados rehechos**: relieve, brillos y sombras más fieles a los originales.
- Ya hay **993/3.169 rótulos traducidos (31,3 %)**; unos 70 MB de descarga incremental.

### Correcciones

- La descarga de texturas vuelve a funcionar: la lista publicada con la v0.7.2 estaba dañada y ni el
  patcher ni el plugin podían leerla.
- «Reina de la Razón» se escribe ya igual en todo el juego; varias misiones de Dawntrail y las notas
  de la historia decían «Reina de Razón».

### Traducción

- **Dawntrail está completo**: pasa del 85,4 % al **100 %** con **42.567/42.567 líneas traducidas**
  (+6.059). Se suman todas sus cinemáticas y los diálogos de PNJ que faltaban.
- Avance global: **746.106/746.106 líneas (100 %)** y **7.021/7.023 hojas OK**; las dos restantes no
  tienen texto traducible. El total baja en 3.890 líneas que no se traducen: los nombres aleatorios
  del creador de personajes y acotaciones de voz que el juego no muestra.

### Herramientas

- El exportador de texturas (`texture-builder export`) va más rápido: cada bloque de 4×4 píxeles
  que se repite en una textura se codifica una sola vez. Las texturas publicadas salen idénticas.
- El exportador muestra en consola el avance (`[n/total] ruta`) de cada textura que tiene que
  codificar.

## v0.7.2

### Texturas traducidas

- **292 rótulos dorados de sistema nuevos**: los avisos de una línea de misiones, duties, FATE,
  vivienda, compañía libre y JcJ, y los que anuncian contenido accesible, desbloqueado o
  completado.
- **22 títulos de jefe más**; ya van 43.
- Ya hay **709/3.169 rótulos traducidos (22,4 %)**.

### Correcciones

- Repaso de las misiones de Dawntrail: más diálogos se adaptan al género de tu personaje, los
  objetivos de misión repetidos usan siempre el mismo texto y varios nombres propios quedan igual
  que en el resto del juego.

### Traducción

- **Todas las misiones de Dawntrail están traducidas**, con la historia principal completa. Con
  esto, el guion de misiones de todo el juego queda al 100 % (264.529 líneas).
- Dawntrail avanza del 70,7 % al **85,4 %**: **36.508/42.755 líneas traducidas** (+6.287). Quedan
  sus cinemáticas y parte de los diálogos de PNJ.
- Avance global: **740.047/749.996 líneas (98,7 %)** y **6.958/7.024 hojas OK (99,1 %)**.

## v0.7.1

### Texturas traducidas

- **33 rótulos de zona nuevos**: las ciudades-estado, el Bosque Negro, La Noscea y el resto de
  zonas principales.
- Primeros **21 títulos de jefe** (el epíteto y el nombre que aparecen al empezar el combate).
- Ya hay **395/3.169 rótulos traducidos (12,5 %)**; unos 4 MB de descarga incremental.

### Plugin de Dalamud

- Con la actualización automática y las texturas activadas, las texturas nuevas se descargan en
  segundo plano sin regenerar ni interrumpir la partida; se aplican al iniciar el juego de nuevo.
- Las notificaciones del plugin ya no desaparecen solas: se quedan hasta que las pulses o las
  cierres.
- El aviso de versión nueva del plugin lleva directamente a sus actualizaciones en `/xlplugins`.

### Correcciones

- **587 textos** que seguían en inglés aunque su traducción ya existía aparecen ahora en
  castellano, sobre todo descripciones de objetos (como los materiales de grado 4 de los
  constructores celestes) y de compañeros (gracias a Yokimitsuro por la contribución).

### Traducción

- Dawntrail avanza del 14,2 % al **70,7 %**: **30.221/42.757 líneas traducidas** (+24.141), con
  buena parte de la historia principal, misiones de rol y de los nuevos jobs, oficios y misiones
  secundarias de zona.
- Avance global: **733.760/749.998 líneas (97,8 %)** y **6.882/7.024 hojas OK (98,0 %)**.

## v0.7.0

### Descarga más ligera

- El patcher y el plugin pesan unos 10 MB menos

### Texturas traducidas (NUEVO)

- Se ha agregado una nueva opción para descargar y generar el mod de traducción con las texturas
  del juego localizadas. Esta opción está desactivada por defecto.
- Primer lote: 258 rótulos de zonas y mazmorras (unos 42 MB de descarga incremental).

### Plugin de Dalamud

- Tarjeta nueva **Descarga de texturas**: muestra cuánto falta por descargar antes de regenerar y
  permite vaciar la caché.
- Casilla **Texturas** junto a las categorías cuando el mod instalado las incluye, sincronizada con
  Penumbra en los dos sentidos.
- Las texturas nunca provocan una regeneración automática.

### Patcher

- Casilla **Incluir texturas traducidas** en las opciones avanzadas, con botón para vaciar la caché.
- Las categorías y la casilla de texturas quedan bloqueadas mientras se genera el mod.

### Correcciones

- Corregidos varios textos con condiciones internas del juego (por ejemplo, listas de objetos que
  cambian según tu clase) que podían mostrarse mal o con datos equivocados.
- Corregidos una decena de textos cuyo formato había quedado dañado al traducirlos, entre ellos
  algunos mensajes del registro al obtener o comprar objetos.
- Corregidos objetos de misión que seguían mostrando su nombre en inglés aunque estaban
  traducidos, como la **Piedra del Valor** («Stone of Courage») de la misión de lancero de nivel 10
  «El valor de la piedra».
- Las columnas que deben quedarse en inglés a propósito ya no reciben traducción por error.
- Plugin: jugar con dos clientes del juego a la vez ya no hace fallar la generación de la
  traducción; el segundo espera a que termine el primero.
- Plugin: un corte de red durante la descarga de texturas ya no deja la generación parada durante
  minutos; se continúa con las texturas ya descargadas.

### Traducción

- Dawntrail avanza del 6,2 % al **14,2 %**: **6.080/42.757 líneas traducidas**.
- Recalculado el avance global del seguimiento: **709.619/749.998 líneas (94,6 %)** y
  **6.473/7.024 hojas OK (92,2 %)**.
- Más textos repetidos del juego aparecen ahora traducidos.
- **Carbuncle** pasa de «Carbúnculo» a **«Carbunclo»**. (Su traduccion correcta al español habria
  sido "Rubí" pero dado que existen otras entidades que usan ese nombre, incluido el propio 
  Carbunclo de Rubí, pues se usa este otro termino), y los **Cairn of Return/Passage** del Palacio
  de los Muertos dejan de ser «mojones» 💩: ahora son el **Túmulo del Retorno** y el **Túmulo del
  Tránsito**.
- Revisión de la traducción

## v0.6.5

### Correcciones

- Corregido un fallo que dejaba sin texto algunas líneas de diálogo y podía bloquear la cinemática
  hasta saltarla (detectado en la misión **All Good Things**). Afectaba a 14 textos: una línea en
  cada una de 12 misiones y la descripción de dos acciones, que se veía cortada.

### Traducción

- Revisión de la traducción

### Dependencias

- Actualizadas Avalonia (12.2.0 → 12.2.1), xunit.v3 (4.0.3 → 4.0.4) y
  xunit.runner.visualstudio (4.0.1 → 4.0.2).
- Actualizada la acción de publicación de releases `softprops/action-gh-release` (3.0.4 → 3.0.5).

## v0.6.4

### Traducción

- Endwalker alcanza el **100 %** en el desglose EXD: **46.996/46.996 líneas traducidas**.
- Recalculado el avance global del seguimiento: **706.008/827.002 líneas (85,4 %)** y
  **6.367/7.024 hojas OK (90,6 %)**.

## v0.6.3

### Traducción

- Recalculado el seguimiento del corpus tras avanzar las quests de Endwalker: **688.783/827.004 líneas
  traducibles (83,3 %)** y **6.021/7.024 hojas OK (85,7 %)**. Endwalker alcanza
  **29.771/46.998 líneas (63,3 %)**.
- Corpus al día con la versión de juego **2026.11.25.0000.0000**.

### Dependencias

- Actualizadas Avalonia (12.1.6 → 12.2.0), Lumina (7.7.2 → 8.0.1), ZstdSharp.Port
  (0.8.8 → 0.9.1) y Markdig (1.3.2 → 1.6.0).
- Actualizada la pila de pruebas: Microsoft.NET.Test.Sdk (18.9.0 → 18.12.0) y
  xunit.runner.visualstudio (4.0.0 → 4.0.1).
- Dejamos de versionar los lockfiles de NuGet y CI usa restore normal, evitando fallos por lockfiles
  de proyectos consumidores desactualizados tras actualizar dependencias (Dependabot).

## v0.6.2

### Traducción

- Avance de la traducción de las quests, misiones y guión principal de Endwalker.

## v0.6.1

### Traducción

- Actualizado el corpus embebido: **667.463/827.004 líneas traducibles (80,7 %)** y
  **5.724/7.024 hojas OK (81,5 %)**

### Plugin de Dalamud

- **Generación más rápida**: el mod se genera repartiendo el trabajo entre varios núcleos y se
  instala sin volver a copiar sus miles de archivos. En un MacBook Air M5, solo este último cambio
  ahorra unos 20 segundos.
- Mientras genera, el plugin trabaja en carpetas propias dentro de la carpeta de mods de Penumbra
  (empiezan por `.ffxivspanish` o `.FFXIVSpanish`) y las borra al terminar.
- **Reportar errata**: el botón nuevo al pie de la ventana y el comando `/ffxives reportar` abren
  el formulario de erratas con la versión del plugin, la del juego y la zona actual ya rellenadas.

### Patcher

- La generación del paquete también reparte el trabajo entre varios núcleos.

## v0.6.0

Esta versión estrena el **plugin de Dalamud**: la traducción ya se puede instalar y mantener desde
dentro del juego, sin generar ni importar paquetes a mano. El patcher de escritorio sigue disponible.

### Traducción
 - Comienza la traducción de Endwalker
 - Revisada nuevamente la traducción, haciendo especial enfasis en los textos de Shadowbringers

### Plugin de Dalamud

- **FFXIV Spanish Translation Manager**: nuevo plugin que genera la traducción dentro del juego, la
  instala como mod de Penumbra y la mantiene al día. Se abre con `/ffxives` y se instala desde un
  repositorio personalizado de Dalamud; la guía está en `docs/PLUGIN.md`.
  Las actualizaciones llegan tan pronto como se actualice el plugin de Dalamud

### Patcher

- **Edición Endwalker**: El patcher ha cambiado un poquito a nivel estético.

### Distribución

- La trauducción se distribuye ahora tambien a través del nuevo plugin de Dalamud. **Se recomienda su uso por encima del patcher clásico**
- La versión de Windows del patcher **deja de publicarse en Nexus Mods** y queda solo en GitHub
  Releases: su análisis de virus marcaba el ejecutable como poco fiable de forma recurrente. Linux y
  macOS siguen en Nexus.

## v0.5.2

Esta versión completa casi por entero el guion de misiones de *Shadowbringers*.

### Traducción

- Completado el lote `quest-shb-002`: **574 hojas** de misiones de *Shadowbringers* y tribus
  aliadas; **23.908 filas** traducidas en 57 unidades, más **1.064** resueltas por gemelos ya
  aprobados. Auditado al 2 % (486 filas, 12 corregidas).
- Completado `quest-shb-luc-001`: **81 hojas** de los arcos de *Luc* (Norvrandt); **4.875 filas**
  nuevas y **210** reutilizadas por gemelos. Auditado al 3 % sin defectos de payload, fidelidad ni
  canon.

- Completado `quest-banshb-002`: **44 hojas y 1.155 filas** de las misiones diarias de las tribus
  qiqirn y enanos de *Shadowbringers*.

- Completado `custom-fes-004`: **38 hojas y 924 filas** de eventos estacionales y colaboraciones
  (2019-2025).

- Resueltas las dudas acumuladas de los lotes de *Shadowbringers*, *Blue Mage* y eventos: unas
  **400 decisiones** aplicadas al corpus y registradas en el glosario y el reparto de personajes
  (trato tú/vos, género, nombres de lugar, Garlean, «del Séptimo Amanecer», hechizos del Pictomante
  y del Mago Negro).

## v0.5.1

### Traducción

- Actualizado el corpus embebido a la versión de juego **2026.11.03.0000.0000**.
- Procesado el delta del parche: **576 filas de 27 hojas** resueltas (**324 aprobadas y 252
  `rejected`**). La validación manual en cliente sigue pendiente.
- Completado el lote `quest-job-sb-aoz-001`: **63 hojas** de misiones de jobs de *Stormblood*, la
  línea del Mago Azul y textos comunes; **4.772 filas aprobadas** y **18 `rejected`**. El smoke-test
  en cliente sigue pendiente.
- Avance parcial en las misiones de *Shadowbringers*: **33 hojas y 2.842 filas** aplicadas y
  auditadas; la tanda sigue abierta.
- Recalculado el progreso global desde los trackers: **627.275/827.240 líneas traducibles (75,8 %)**
  y **4.975/7.024 hojas OK (70,8 %)**.

### Patcher

- Actualizado el SDK de .NET a **11.0.100**.

## v0.5.0

Esta versión arrannca con la traducción de Shadowbringer y todo el contenido del parche final de Dawntrail
(Beastmaster y capitulo final de la MSQ).

### Traducción

- ***Shadowbringers*, tramo grande** (`shb-mix-001`): **105 hojas, 8.780 filas**. Cubre entregas
  del Cristalario, conversación de PNJ por Norvrandt, las cinemáticas `VoiceMan` de la 05000 a la
  05505, las misiones de rol de sanador (`LucKba`) y las tribus pixie (`BanPix`) y qiqirn
  (`BanQiq`).

- **Contenido nuevo del parche 7.56**: **11.332 filas** procesadas en ocho lotes, sin dejar
  ninguna fila pendiente de revisión.

  - **Domador de bestias / Adiestrador (ADI)**: el kit completo del job — **1.610 filas** entre 
  acciones, rasgos, estados y descripciones—, más las **49** de nombres de familiar y ataque básico.

  - **Minijuego del Crisol de los Indómitos**: **1.139 filas** de objetos, mascotas, bonificaciones 
  y rótulos de tableros

  - **Arco narrativo del Cuarto reflejo**: **473 filas** con Alphinaud, Estinien y Visna.

  - **Objetos, criaturas y mundo**: **1.428 filas**; **816** de interfaz y mensajes de sistema, 
  **1.218** de créditos, y **140** de revalidación de las filas que el parche modificó.

- **Reclasificadas 26 hojas** que el tracker daba por «sin texto localizable»: el parche las pobló
  con **3.144 filas** de texto real, casi todas guion del job nuevo y del arco del Cuarto.

- **Correcciones de coherencia** arrastradas de versiones anteriores: barridos de `señor Chai` →
  **maestro Chai**, restos de inglés en nombres de criatura (`crab de lava`, `drake domesticado`,
  `vampire bat`, `serpent marino`…), y el bloque de efectos de la *Hamburguesa del Archon*, que era
  la única de 592 descripciones de comida que seguía mostrando `EXP Bonus:` y `Duration:` en inglés.

### Patcher

- **Paquete Penumbra por categorías** (formato v4 de Penumbra): el mod se emite con **diez opciones
  independientes** — Misiones · Nombres y lugares · Clases y jobs · Objetos · Objetos de evento ·
  Coleccionables · Acciones · Logros · Registro · Interfaz—, que se activan y desactivan por
  separado desde Penumbra. Las hojas sin categoría asignada caen en *Interfaz* en lugar de quedar
  fuera del paquete.

## v0.4.3

Versión centrada en la **calidad** de lo ya traducido más que en volumen nuevo: una campaña de
revisión trilingüe (EN + FR → ES) sobre el guion existente y corrección de errores (gracias a quienes reportaron fallos)

- **Misiones de job de *Stormblood***: traducidas las líneas completas de **samurái**
  (`quest-jobsam-001`, **889 filas**) y **mago rojo** (`quest-jobrdm-001`, **1.134 filas**), en doce
  sub-lotes de nivel 50 a 70.
- **Campaña exhaustiva de revisión de calidad**: Muchos cambios para enumerarlos.. pero resumiendo:
  > Se acaba con la formulacion de "alma aventurera" y similares
  > Revisión de flexión de género del personaje
  > Correcciones varias
- **Herramientas**: el validador de SeString acepta una condicional de género propia de la
  traducción junto a los payloads del original, y añade diagnóstico por multiconjunto de bytes de
  control; el detector de fugas de inglés de `BatchVerify` acota su lista de excepciones por hoja.


## v0.4.2

- ***Stormblood* al 100 %**💪🥳🎉⚔️: **31.689/31.689 líneas traducidas** , frente a las 17.854 (56,3 %) de
  v0.4.1.
- Cerrado el tramo final de la historia principal de *Stormblood* con tres lotes:
  `quest-stmbda-msq-005` (**63 hojas**), `-006` (**114 hojas**) y `-007` (**92 hojas**). Cubren
  desde la Estepa de Azim y Reunión hasta Ala Mhigo, Rhalgr y los epílogos de parche 4.x.
- Completadas las **59 hojas** de las tribus **ananta** y **namazu** de *Stormblood*
  (`quest-ananta-namazu-001`, **2.111 filas**).
- Traducidas las **8 hojas** de `custom-cts-009-001` (Palacio de los Muertos 4, tintes, gremio de
  aventureros).
- Localizada la hoja **`Hud`** de la interfaz (gracias a Ophelia Manito por la pequeña contribución)
- Revisada la calidad de la traducción y arreglo de varios fallos de traducción realizados a lo largo de las versiones 0.4.X
- Recuento global recalculado desde el corpus: **588.999/809.234 líneas traducibles (72,8 %)** y
  **4.604/6.987 hojas completadas (65,9 %)**. El denominador baja respecto a v0.4.1 porque la cifra
  anterior no cuadraba con la suma de los dominios; ahora ambas coinciden.

## v0.4.1

- Actualizado el corte del corpus a **567.505/814.328 líneas traducibles (69,7%)** y
  **4.157/6.988 hojas completadas (59,5%)**. El recuento incorpora dos hojas que estaban fuera
  del seguimiento por dominio: `CharaMakeName` y `KTGTypeWordTextData`.
- *Stormblood* sube al **56,3 %**: **17.854/31.689 líneas traducidas**, frente a las
  13.112 de v0.4.0.
- Cerrados tres nuevos lotes de historia principal de *Stormblood* (`quest-stmbda-msq-002`, `-003` y `-004`):
  **135 hojas** de guion; también se completa un lote de **12 hojas** de
  eventos estacionales.
- Revisadas las últimas filas pendientes de validación y corregido el texto de un objeto de misión:
  «registro muy desgastado».
- Traducidas algunas cosas que quedaron pendientes del evento de la Verbena de este año (las conversaciones con las Pregoneras)

## v0.4.0

- *Stormblood* entra en juego: la expansión pasa del **0,0 % al 41,4 %**, con
  **13.112/31.689 líneas traducidas** entre historia principal, secundarias, tribales,
  cinemáticas y conversaciones de NPC.
- Traducido el primer gran tramo de la historia principal de *Stormblood* (**70 hojas**,
  **3.000 filas**): la Marca de Rhalgr, los Confines, los Picos, el viaje a Kugane, el Mar Rubí y
  la Confederación, Sui-no-Sato, Susano, Yanxia y la Casa de los Fieros, la infiltración en el
  castillo de Doma, la Estepa de Azim, Reunión, los Mol y el Trono del Alba.
- Completadas las **11 hojas** de misiones secundarias de *Stormblood* (**469 filas**) y las
  **40 hojas** de las tribus **kojin** y **ananta** (**1.821 filas**).
- Completadas **todas las conversaciones regionales y de Eureka de *Stormblood***:
  **119/119 hojas** y **4.392/4.392 filas (100,0%)**
- Nuevo lote de eventos estacionales pasados.
- Traducidas **11 hojas** de misiones secundarias variadas
- Corregido un fallo del empaquetador que dejaba sin traducir filas idénticas byte a byte: los
  payloads traducidos ahora se propagan a todas sus gemelas deduplicadas.
- Barridos globales de coherencia
- Cambios varios
- Progreso global: **559.353/808.958 líneas traducibles (69,1%)** y **3.989/6.986 hojas completadas
  (57,1%)**, frente al 67,5% y 53,1% de v0.3.4. En total, **+13.529 líneas** y **+279 hojas**.
- Actualizado el SDK de .NET a 10.0.400 y las dependencias de pruebas (xUnit runner 4.0.0,
  Microsoft.NET.Test.Sdk 18.9.0).

  ## v0.3.5

- Actualizado patcher a la versión 2026.08.11.0000.0000 de FFXIV para que no os salga el warning por usar versiones diferentes
- Sin más cambios reales respecto a la v0.3.4

## v0.3.4

- ¡Nuevo hito alcanzado! ¡TODO el contenido de *Heavensward* está totalmente traducido! ⚔️🥳
  **25.274/25.274 líneas (100,0%)** entre historia principal, secundarias, tribales, cinemáticas y
  conversaciones de NPC de la expansión.
- Cerrada la historia principal de *Heavensward*: **472/472 hojas** de MSQ completadas, incluido el
  tramo final `HeaVnb`, `HeaVnc`, `HeaVnd`, `HeaVne`, `HeaVnf`, `HeaVng`, `HeaVnm`, `HeaVnr` y
  `HeaVny`.
- Traducidos **todos los eventos estacionales y colaboraciones**: Heavensturn, Valentione, Little
  Ladies' Day, Hatching-tide, Moonfire Faire, The Rising, All Saints' Wake y Starlight
  (**4.144 filas**), más el cierre de los eventos pendientes de *Heavensward* (`FesXms`, `FesAnv`,
  `FesPdy`, **625 filas**).
- Nuevo lote de diálogos de contenido: Palacio de los Muertos, Cielo Empíreo, Eureka Orthos, marcas
  élite de *Dawntrail*, NPC de mago azul, Isla Santuario, revanchas del Arcadion, trovador errante de
  *Dawntrail* y entregas personalizadas de Anden y Margrat.
- Corpus actualizado a la versión de juego **2026.08.05.0000.0000**, con el delta del parche
  incorporado y el nuevo banner de reputación traducido.
- Barridos de coherencia y terminología: nombre de la Agencia de Viajes de Tural unificado en todo el
  corpus y ratificadas 147 acuñaciones goberas; el corpus queda sin filas pendientes de revisión.
- Progreso global: **545.824/808.960 líneas traducibles (67,5%)** y **3.710/6.986 hojas completadas
  (53,1%)**, frente al 66,1% y 50,0% de v0.3.3.
- Actualizado el SDK de .NET a 10.0.303 (runtime 10.0.11), que corrige la vulnerabilidad de
  denegación de servicio CVE-2026-62901 del runtime con el que se compilan los ejecutables.

## v0.3.3

- Actualizado el corpus con **17.648 líneas nuevas aprobadas** y **545 hojas completadas**. El
  progreso global alcanza **534.529/808.960 líneas traducibles (66,1 %)** y
  **3.490/6.986 hojas completadas (50,0 %)**.
- Gran avance de *Heavensward*: pasa del **18,9 % al 78,5 %**, con
  **19.907/25.274 líneas traducidas**.
- Traducidos amplios bloques de la historia principal de *Heavensward* (`HeaVna` y `HeaVnz`),
  incluido el avance parcial del lote actual hasta `HeaVnz913`.
- Traducidas las cadenas de misiones tribales de los **Vanu Vanu**, los **gnath** y los
  **moguris** de *Heavensward*.
- Completado el lote de subtítulos de cinemáticas de *Heavensward* iniciado en v0.3.1:
  **17 hojas y 2.536 filas** de `VoiceMan 03000-03501`, ya sin filas pendientes de revisión.
- Añadidos diálogos regionales y de NPC de Ishgard, Coerthas, Dravania, Idíllshire, Mar de Nubes
  y la Diadema, además de cazas, Firmamento, Bozja, trovadores errantes, entregas personalizadas e
  Isla Santuario.
- Nuevos barridos de calidad y coherencia del corpus: tratamientos de personajes, género,
  terminología, puntuación y payloads SeString revisados junto con cada lote.

## v0.3.2

- Corregido el crash al abrir «Cambiar de Mundo» desde un aetheryte. El serializador SeString ahora
  usa la codificación extendida correcta cuando un cuerpo macro o run supera 206 bytes, sin acortar
  ni omitir la traducción española del panel.

## v0.3.1

- Revisión exhaustiva trilingüe (inglés, francés y alemán) de las **105.113 filas aprobadas** de
  misiones y diálogos: **314 lotes completados y 9.628 correcciones directas**, además de barridos
  globales de coherencia, gramática, género, puntuación y terminología.
- Primeros bloques de cinemáticas de *Heavensward* traducidos (`VoiceMan 03000-03300`): el progreso
  de la expansión sube del **11,4 % al 18,9 %**.
- Sustituida la compresión Brotli del corpus por Zstandard y restaurada su distribución embebida
  dentro del ejecutable single-file en Windows; ya no es necesario distribuir `translations.dat`
  por separado.
- La versión de Windows vuelve a compilarse y empaquetarse en un runner nativo de Windows.
  También se ha desactivado la compresión interna del bundle single-file para mitigar falsos
  positivos antivirus.

## v0.3.0

- ¡Nuevo hito alcanzado! ¡TODO el contenido de A Realm Reborn está totalmente traducido! 🥳🥳🥳
- ¡Nueva imagen! ¡Nuevo Patcher! 🎉
- Todo el nuevo contenido de la version 7.55 localizado en prioridad (incluido el futuro evento de FF7 en el Gold Saucer)
- Actualizado fichero README.md para reflejar estado del avance de la traducción basado en expansiones.

Ahora en adelante, empezaremos a localizar el contenido de Heavensward ⚔️

## v0.2.5

- Hotfix que impedia funcionar la aplicación en su ultima version
- Upgrade de la versión de Avalonia
- Validación de los ejecutables en el workflow CI para evitar futuras regresiones
- Sin cambios en la traducción con respecto a la anterior version

## v0.2.4

- Actualizado el corpus de traducciones embebido con **16.032 líneas nuevas aprobadas**. El progreso total alcanza **489.994/802.221 líneas traducibles (61,1 %)**, frente al 59,1 % de v0.2.3.
- Gran ampliación de misiones y diálogos de *A Realm Reborn*:
  - Más tramos de la historia principal de ARR
  - Nuevas misiones secundarias de las cadenas de quests de ARR
  - Misiones de las tribus bestia amalj'aa, sahagin e ixal
  - Misiones de job de *Heavensward* de astrólogo, caballero oscuro, monje, paladín e invocador, además del arco de las armas reliquia.
  - Más contenido de eventos estacionales y textos de Exploración Cósmica.
- Terminología revisada en todo el corpus: **Velo / Velo Negro** pasa a ser **Espesura / Espesura Negra**, con sus variantes regionales y referencias relacionadas actualizadas de forma consistente.
- Actualizadas dependencias y herramientas de desarrollo: SDK de .NET 10.0.302, Lumina 7.6.0, Lumina.Excel 7.5.0, Tmds.DBus.Protocol y Microsoft.NET.Test.Sdk. Añadida comprobación semanal de actualizaciones con Dependabot.

## v0.2.3

- Flexión de género del personaje: el patcher ahora genera condicionales de género nativos del juego, de forma que los diálogos concuerdan con el género del personaje del jugador (Guerrero/Guerrera de la Luz, aventurero/aventurera...).
- Actualizado el corpus de traducciones embebido (~47.000 líneas nuevas aprobadas):
  - Misiones de gremio post-Heavensward de TODAS las clases de crafteo y recolección: Alquimista, Minero, Carpintero, Curtidor, Armero, Pescador, Culinario, Botánico y Herrero (~90 hojas).
  - Historia principal ARR: parches 2.1 a 2.3 (bloques `GaiUse211-216` y lote `msq22`: apertura, Ul'dah y refugiados de Doma).
  - Lore y progreso: `MJIProgress` (Isla del Vagabundo), `WKSCosmoToolName` y arranque de `WKSMechaEventData` (Cosmic Exploration).
- Progreso total: 473.962/802.280 líneas (59,1%, antes 53,0%). Crafting/recolección al 74,2%, minijuegos/eventos al 99,8%, lore/diarios y eventos explícitos al 100%.
- Barrido tipográfico de todo el corpus: guiones de caja (U+2500) sustituidos por rayas (—) según la puntuación española.
- Ronda de canon ratificada por entrevista: decisiones de terminología y estilo aplicadas de forma coherente a todo el corpus.
- Correcciones de parcheo (vendor): auto-corrección de etiquetas de campo permutadas en `ExdPatcher` — filas que antes fallaban en silencio (biografías del Bozja Notebook, `Perform`, `Snipe`, `QTE`...) ahora se aplican al 100%.
- Arreglado falso positivo en la verificación del patcher.

## v0.2.2

- Actualizado el corpus de traducciones embebido con 8 lotes nuevos (~6.300 filas aprobadas, +16.769 líneas exactas):
  - Misiones de gremio y clase: Armero, Herrero, Culinario, Conjurador y Gladiador (29 hojas).
  - Misiones GaiUsa (`GaiUsa101-308`, 26 hojas).
  - Misiones de la Bandada de Syldra (`BanSyl005-301`, 22 hojas).
  - Eventos de temporada (años pasados): Starlight, All Saints' Wake, Moonfire Faire, Valentione, Hatching-tide, Little Ladies' Day y Gold Saucer (18 hojas).
  - Guías de raid y duty (12 hojas).
  - Tiendas y teleports (24 hojas).
  - Gimmicks: `GimmickBill`, `GimmickYesNo`, Halloween y pesca oceánica.
  - Textos custom: guías de principiante, avisos PvP, pistas de Notorious Monsters, Unukalhai, Tríada Bélica y diálogos regionales (33 hojas; dominio custom completo, 82/82 ficheros).
- Progreso total: 426.936/804.955 líneas (53,0%, antes 50,7%). Combate/duties al 99,9%, Mundo/NPCs al 100%, eventos explícitos al 98,5%.
- Coherencia de terminología: auditoría y canon-lint en todos los lotes
- Página de Nexus Mods actualizada: enlace de release y versión de Linux publicados.

## v0.2.1

- Actualizado el corpus de traducciones embebido (`translations.dat`), regenerado por primera vez desde Linux.
- Quitado fléxión de género con @ en toda la traducción. (muy artificial y forzado)
- ~9.900 líneas nuevas traducidas y aprobadas:
  - Revisión de calidad de traducción de la v0.2.0
  - Nuevas misiones de historia principal ARR (bloques `ManFst006-304` y `GaiUse606-616`).
  - Mazmorras profundas (Deep Dungeon) traducidas.
  - FATEs (`FateEvent`, primer lote).
  - TODAS las misiones de Hildibrand (Dawntrail incluido)
  - Acciones y combate: `ActionComboRoute`, `AozActionTransient`, `BgcArmyAction`, `AOZScore` y atributos base (`BaseParam`).
  - Textos del buscador de contenidos (`ContentFinderConditionTransient`).
- Correcciones de calidad en el corpus: filas no localizables depuradas y arreglo de traducciones que partían por error del francés/alemán.
- Mejorada la detección automática de la ruta del juego, especialmente en Linux

## v0.2.0

- README.md ahora informa del avance actual de la traducción
- Gran ampliación de contenido de misiones y diálogos (15.901 lineas traducidas):
  - 146 nuevas sheets `quest/` traducidas respecto al corte anterior, excluyendo los commits de extracción masiva.
  - Nuevas líneas de historia principal ARR, incluyendo bloques `GaiUse`, `GaiUsd`, `ManFst`, `ManSea` y `ManWil`.
  - Nuevas misiones de clase para arquero, conjurador, lancero y pícaro.
  - Nuevas misiones tribales Amalj'aa y sílfides.
  - Nuevas misiones estacionales: Halloween, Heavensturn, Little Ladies' Day y eventos relacionados.
  - Nuevas misiones de Hildibrand/Manderville (`ChrHdb`).
- Ampliado el soporte del patcher para familias completas de sheets de guion:
  - `quest/`, `custom/`, `content/`, `cut_scene/`, `dungeon/`, `guild_order/`, `leve/` y `opening/` ahora se agrupan automáticamente en la categoría `misiones`.
- Añadidas más sheets de contenido instanciado y scripts de sistema:
  - Deep Dungeon / Deep Dungeon 2, Halloween entrance, entradas de dungeon, guild orders, leves, openings y NPCs/servicios comunes.
- Validado que las 549 sheets empaquetables del corpus local quedan cubiertas por categorías conocidas.

## v0.1.3

- Añadidas nuevas sheets traducidas al listado de categorías del patcher.
- Revisado lote de traducción de la v0.1.0
- Arreglada gramática chunga de la traducción de la mayoria de los emotes. (aun se puede mejorar)
- 9987 lineas nuevas traducidas
- Nuevas sheets de `misiones`:
  - `custom/000/ComDefFreeCompany_00076`
  - `custom/000/ComDefGCSupplyDuty_00075`
  - `custom/000/ComDefGrandCompany_00046`
  - `custom/000/ComDefGrandCompanyOfficer_00073`
  - `custom/000/ComDefSanction_00086`
  - `custom/000/RegFstAdvGuild_00005`
  - `custom/000/RegFstAetheryteGuid_00032`
  - `custom/000/RegFstArcGuild_00008`
  - `custom/000/RegFstCnjGuild_00023`
  - `custom/000/RegFstCnjPreach_00024`
  - `custom/000/RegFstEternalCeremonyGuideHall_00017`
  - `custom/000/RegFstEternalCeremonyGuideRoom_00016`
  - `custom/000/RegFstHrvGuild_00033`
  - `custom/000/RegFstInnInfo_00022`
  - `custom/000/RegFstLncGuild_00007`
  - `custom/000/RegFstMagicItemTips_00045`
  - `custom/000/RegFstTanGuild_00030`
  - `custom/000/RegFstWdkGuild_00029`
  - `custom/000/RegSeaAcnGuild_00089`
  - `custom/000/RegSeaAdvGuild_00050`
  - `custom/000/RegSeaAetheGuid_00051`
  - `custom/000/RegSeaArmGuild_00056`
  - `custom/000/TstPlnCmpFCCounter_00035`
  - `custom/000/TstPrgTest_00001`
  - `custom/001/ComDefFreeCompanyCrest_00101`
  - `custom/001/ComDefFreeCompanyReward_00100`
  - `custom/001/ComDefFrontLine_00182`
  - `custom/001/ComDefHousingOfficer_00136`
  - `custom/001/ComDefMobOfficer_00180`
  - `custom/001/ComDefSuspendedMateria_00103`
  - `custom/002/ComDefMobHuntBoard_00202`
  - `custom/003/ComArmGcArmyEnterLobby_00325`
  - `custom/003/ComArmGcArmyInterview_00345`
  - `custom/003/ComArmGcArmyOfficer_00342`
  - `custom/003/ComArmGcArmyTraining_00344`
  - `cut_scene/022/VoiceMan_02200`
  - `cut_scene/023/VoiceMan_02300`
  - `cut_scene/024/VoiceMan_02400`
  - `cut_scene/024/VoiceMan_02401`
  - `cut_scene/025/VoiceMan_02500`
  - `opening/OpeningGridania`
  - `opening/OpeningLimsaLominsa`
  - `opening/OpeningUldah`
  - `quest/000/GaiUsd020_00090`
  - `quest/000/GaiUsd501_00043`
  - `quest/000/GaiUsd502_00044`
  - `quest/000/GaiUse401_00052`
  - `quest/000/GaiUse402_00053`
  - `quest/000/GaiUse415_00084`
  - `quest/000/ManFst000_00083`
  - `quest/004/ManFst005_00445`
  - `quest/005/ManFst306_00514`
  - `quest/005/ManFst405_00520`
  - `quest/005/ManFst503_00524`
  - `quest/005/ManSea000_00541`
  - `quest/005/ManSea005_00543`
  - `quest/005/ManWil000_00548`
  - `quest/005/ManWil005_00550`
- Nuevas sheets de `interfaz`:
  - `ChatBubbleType`
  - `CircleActivity`
  - `TopicSelect`
- Nuevas sheets de `items`:
  - `AquariumWater`
  - `BankaCraftWorks`
  - `CabinetSubCategory`
  - `ChocoboRaceItem`
  - `CollectablesShop`
  - `CollectablesShopItemGroup`
  - `CompanyCraftDraft`
  - `CompanyCraftDraftCategory`
  - `CompanyCraftManufactoryState`
  - `CompanyCraftType`
  - `CraftLeveTalk`
  - `CraftType`
  - `DisposalShop`
  - `DisposalShopFilterType`
  - `EurekaAetherItem`
  - `EurekaMagiciteItemType`
  - `FccShop`
  - `FittingShopCategory`
  - `FittingShopItemSet`
  - `GCShopItemCategory`
  - `GilShop`
  - `GlassesStyle`
  - `HousingAppeal`
  - `HousingEmploymentNpcRace`
  - `HousingMateAuthority`
  - `HousingMerchantPose`
  - `HousingPlacement`
  - `HousingPreset`
  - `HousingRenovation`
  - `HousingUnplacement`
  - `HugeCraftworksNpc`
  - `HWDCrafterSupplyTerm`
  - `InclusionShop`
  - `InclusionShopCategory`
  - `InclusionShopWelcomText`
  - `LotteryExchangeShop`
  - `MJICraftworksObjectTheme`
  - `MJIItemCategory`
  - `RecipeSubCategory`
  - `SharlayanCraftWorks`
  - `SpecialShop`
  - `Stain`
  - `TomestoneConvert`
  - `TofuBg`
  - `TofuEditParam`
  - `TofuObject`
  - `TofuObjectCategory`
  - `TofuPreset`
  - `TofuPresetCategory`
  - `Treasure`
  - `ValentionSweetsMaterial`
  - `ValentionSweetsRecipe`
  - `Warp`
  - `WKSItemSubCategory`
  - `YKW`
- Nuevas sheets de `logros`:
  - `AchievementKind`
  - `ContentsNote`
  - `ContentsNoteCategory`
  - `Description`
  - `DescriptionStandAloneTransient`
  - `VVDVoteRouteLabel`
- Nueva sheet de `nombres`:
  - `BeastReputationRank`
- Nueva sheet de `eventos`:
  - `EventItemCategory`
- Nueva sheet de `coleccionables`:
  - `OrchestrionCategory`

## v0.1.1

- Añadida sección de resolución de problemas frecuentes en README.md
- Arreglada release y falso positivo de virustotal para release de NexusMods.

## v0.1.0

- Añadido CHANGELOG.md
- Añadido Aviso Legal
- Deprecado soporte para Macs antiguos
- Añadida automatizacion de publicación de release en Nexus Mods
- Metadatos enriquecidos del mod (`meta.json` del `.pmp`):
- La consola de la aplicación ahora permite seleccionar texto con el ratón y copiarlo con Ctrl+C.
- Correcciones de parcheo (vendor): alias posicionales `Column{i}` en `ExdPatcher` y resolución de campos SeString en miembros de colección.
- Añadidas nuevas sheets traducidas al listado de categorías del patcher para que aparezcan bajo los toggles existentes del panel avanzado.
- 8271 lineas nuevas traducidas
- Nuevas sheets de `misiones`:
  - `AirshipExplorationLog`
  - `AnimaWeaponFUITalkParam`
  - `CompleteJournal`
  - `ContentUICategory`
  - `DescriptionString`
  - `InstanceContentTextData`
- Nuevas sheets de `interfaz`:
  - `ContentsTutorialPage`
  - `EmjAddon`
  - `EventTutorial`
  - `EventTutorialPage`
  - `FGSAddon`
  - `FieldMarker`
  - `FurnitureCatalogCategory`
  - `GuideTitle`
  - `GuildleveAssignment`
  - `GuildleveAssignmentTalk`
  - `GuildOrder`
  - `HWDDevLevelWebText`
  - `Marker`
  - `McGuffinUIData`
  - `MJIDisposalShopUICategory`
  - `MJIHudMode`
  - `MYCTemporaryItemUICategory`
  - `OmikujiGuidance`
  - `PerformGuideScore`
  - `Platform`
  - `QuestRedoChapterUI`
  - `QuestRedoChapterUICategory`
  - `QuestRedoChapterUITab`
  - `QuickChatTransient`
  - `SpearfishingEcology`
  - `SubmarineExplorationLog`
  - `TextCommandParam`
  - `WarpLogic`
  - `WebGuidance`
  - `WKSNextPlanetGuidance`
  - `WKSPraiseUI`
  - `YardCatalogCategory`
- Nueva sheet de `clases`:
  - `ClassJobActionUICategory`
- Nuevas sheets de `items`:
  - `BuddyEquip`
  - `DeepDungeonEquipment`
  - `Glasses`
- Nueva sheet de `nombres`:
  - `DawnMemberUIParam`
- Nueva sheet de `coleccionables`:
  - `CompanionTransient`
