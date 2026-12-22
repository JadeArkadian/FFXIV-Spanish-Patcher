# Compatibilidad entre versiones de FFXIV

## Principio

Cada versión del plugin se prepara para una versión concreta de FFXIV
(`data/recommended-game-version.txt`). Al cargar, la compara con la instalada (`ffxivgame.ver`). La
comparación es una igualdad exacta de cadenas: el programa no intenta decidir cuál es más antigua.

Una diferencia no bloquea nada. El plugin trabaja en modo *best effort*: traduce todo lo que
encaja, omite lo que no y muestra las dos versiones en su ventana. No pide confirmación, porque
puede estar cargando durante el arranque del juego.

Un parche puede afectar a dos cosas distintas: los textos y el código del juego.

## Textos: qué se omite

Los textos se preparan con el pipeline a partir de los archivos instalados. Cada fila lleva la huella
del texto original, y solo se traduce si coincide con la del juego.

| Situación | Acción | Resultado posible |
| --- | --- | --- |
| Hoja EXH inexistente | Omitir hoja y contar entradas | Parcial |
| Fila fuera del rango de páginas | Omitir fila y agrupar aviso por hoja | Parcial |
| Página EXD inexistente o ilegible de forma aislada | Omitir página y contar entradas | Parcial |
| Texto original cambiado o no encontrado (`miss`) | Omitir la fila | Parcial |
| SeString incompatible | Omitir la fila | Parcial |
| Variante EXD no soportada | Omitir página y avisar | Parcial |
| Coincidencia baja con versiones iguales o desconocidas | Abortar por contaminación | Fatal |
| Coincidencia baja con versiones distintas | Conservar páginas válidas | Parcial |
| Ninguna traducción aplicada | Abortar | Fatal |
| Ninguna página legible | Abortar por datos del juego | Fatal |
| Error de escritura o de integridad | Abortar | Fatal |

Un resultado parcial traduce menos, pero es válido. Uno fatal muestra **No se pudieron preparar los
textos** con el motivo, y el juego sigue en su idioma.

Los textos preparados se guardan en `texts.bin`, con una marca que une la versión del plugin, la del
juego y el corpus. Si cambia cualquiera de las tres, se preparan de nuevo.

## Código del juego: qué se comprueba

El plugin localiza las funciones del juego por su firma, y lee de su código la forma de la memoria
que toca. Antes de enganchar nada comprueba que cada firma aparece una sola vez y que la forma es la
esperada.

| Lo que falla | Qué pasa |
| --- | --- |
| Carga o liberación de filas, asignador de memoria, escritura de textos o rótulos de ventana | **Esperando actualización**. No se engancha nada y el juego sigue en su idioma |
| Forma de una fila, ya en marcha | **Esperando actualización**. Lo traducido vuelve al idioma del juego |
| Lista de hojas cargadas o tabla de filas | Lo que se cargó antes que el plugin se traduce cuando el juego lo vuelve a cargar |
| Composición de textos | Los textos compuestos se ven en castellano, pero algunos no cambian con la tecla |
| Nombres de personajes, títulos o tooltips | Se ven en castellano, pero no cambian al momento con la tecla |
| Texturas | Se ven las originales. Los textos siguen traducidos |

El diagnóstico (**Copiar diagnóstico**) dice qué parte ha fallado.

Además, si el juego se cierra dos veces seguidas en los primeros 15 segundos, la siguiente sesión
arranca sin traducir (**Desactivada por precaución**).

## Texturas

Cada textura publicada lleva la huella de la imagen original. Si un parche cambia la original, esa
textura no se usa hasta que se publique una nueva.

## Comprobación tras un parche

Antes de abrir el juego, este test busca las firmas y las formas de memoria en el ejecutable
instalado, y dice cuáles faltan:

```bash
FFXIV_GAME_DIR=<ruta>/game dotnet test --project tests/FFXIVSpanishPatcher.Plugin.Tests -c Release
```
