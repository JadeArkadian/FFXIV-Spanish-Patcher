# Plan de implementación v0.7.0 — texturas localizadas

> Sale de la entrevista de diseño y del PoC del 2026-11-20. Las decisiones de la sección 2 están
> cerradas; no reabrirlas sin motivo nuevo. Borrar este documento al publicar v0.7.0.

## 1. Objetivo de producto

Traducir las texturas del juego que llevan texto (rótulos, logos, mensajes estilizados) y
entregarlas dentro del mismo mod de Penumbra que el texto:

- los `.psd` fuente se versionan en **FFXIV-Spanish**;
- un tool de mantenedor los exporta a `.tex` y los publica en un **repo de datos dedicado**;
- patcher y plugin ganan una sección «Texturas» con una casilla que las incluye o excluye del mod;
- las texturas no van embebidas: se descargan en segundo plano a una caché local, solo el delta;
- v0.7.0 entrega la infraestructura completa y un primer lote pequeño de texturas. El diseño debe
  aguantar el alcance total (~4800 texturas en `ui/icon/12xxxx/en/`).

## 2. Decisiones cerradas

| Área | Decisión |
| --- | --- |
| Fuente | `.psd` en FFXIV-Spanish con Git LFS (servidor en el NAS, por SSH), en carpeta que replica la ruta del juego |
| Quién exporta | El mantenedor, con un tool; el usuario final nunca ve `.psd` ni tipografías |
| Píxel final | Composite aplanado del `.psd` (guardado con «Maximizar compatibilidad») |
| Alta/baja resolución | Un `.psd` (el grande, `_hr1`); la pequeña sale por reescalado; `.psd` propio opcional |
| Mapeo | Sin manifiesto manual: dimensiones y mipmaps se leen de la textura original del juego local |
| Formato `.tex` | BC7 (`0x6432`) para todas; validado en juego |
| Transporte | Un fichero `.tex.zst` (Zstandard nivel 19) por textura |
| Almacén | Rama `main` de un repo de datos dedicado; descarga directa por raw, textura a textura |
| Versionado | Canal vivo, independiente de las releases del patcher/plugin |
| Casilla | Apagada por defecto; marcarla no descarga nada: las texturas se bajan al generar el mod (patcher) o al regenerarlo (plugin), de forma reanudable |
| Bloqueo | Patcher: si las texturas pedidas no se consiguen todas, la generación falla en vez de salir sin ellas. Plugin: regenera con las que tenga y lo avisa |
| Actualizaciones | Plugin: descarga el delta y regenera solo. Patcher: avisa, descarga y espera a «Generar» |
| Penumbra | Mismo mod; las texturas son una opción aparte, sincronizada con la casilla |
| Parche del juego | Textura cuya original cambió: se omite del mod y se avisa |
| Caché | Local, con opción de purga |
| Tipografías | Toda fuente personalizada (derivada) se versiona en `data/textures/fonts/` con su script; la fuente base comercial, no |
| Legal | Las texturas son recreaciones propias y se redistribuyen completas |
| Texto de rótulos | Zonas, regiones y duties copian el `target` del corpus letra por letra; artículo inicial como el francés. Lo no traducido espera en un lote final |
| Alcance de v0.7.0 | Infraestructura completa + un solo lote de prueba (256 rótulos de zona y duty ya hechos). El resto de lotes, después |
| Edición de `.psd` | Automática con `photocraft-cli`; inventario, normas y avance en `data/translations/status/TEXTURAS.md` de FFXIV-Spanish |

Cifras del PoC (33-41 texturas reales): BC7 equilibrado ~46 dB; BC7 + zstd-19 ~10x. Extrapolado al
alcance total: ~350 MiB de descarga, ~3,5 GiB instalados.

## 3. Límites no negociables

- No embeber texturas en el ejecutable ni en el ZIP del plugin.
- No descargar nada con la casilla apagada.
- No dejar en la caché ficheros a medias ni sin verificar su huella.
- No hacer IO, descarga ni descompresión en el hilo de framework/render del plugin.
- No reescribir las texturas del mod instalado si su huella de conjunto no cambió.
- No añadir dependencias al cliente: Zstandard y `HttpClient` ya están.
- No tocar los `.psd` desde el tool: solo lectura.
- No versionar `.tex` ni `.tex.zst` en FFXIV-Spanish ni en este repo.

## 4. Arquitectura

### 4.1 Tres repositorios

```text
FFXIV-Spanish                      fuente editable
  data/textures/psd/ui/icon/120000/en/120001_hr1.psd
  data/textures/psd/ui/icon/120000/en/120001.psd      (opcional: sustituye al reescalado)
  data/textures/fonts/                                 (solo licencia libre, con su licencia)

FFXIV-Spanish-Textures (nuevo)     canal de distribución
  manifest.json
  tex/ui/icon/120000/en/120001_hr1.tex.zst
  tex/ui/icon/120000/en/120001.tex.zst

FFXIV-Spanish-Patcher              tool de exportación + clientes
  tools/XivSpanish.TextureBuilder/
  src/FFXIVSpanishPatcher.Pipeline/   (caché, descarga, inclusión en el árbol del mod)
```

### 4.2 Manifiesto

```json
{
  "schema": 1,
  "textures": [
    {
      "path": "ui/icon/120000/en/120001_hr1.tex",
      "sha256": "<huella del .tex.zst>",
      "size": 123456,
      "vanillaSha256": "<huella del .tex original del juego al exportar>",
      "sourceSha256": "<huella del .psd; solo la usa el tool para exportar incremental>"
    }
  ]
}
```

- `schema` desconocido: el cliente desactiva las texturas y pide actualizar.
- Delta: el cliente compara `path` + `sha256` con la caché; baja lo que falta, borra lo que sobra.
- Detección barata de cambios: GET condicional del manifiesto (`ETag`).
- Carrera con un push a mitad de descarga: una huella que no coincide provoca una sola relectura
  del manifiesto y reintento; si vuelve a fallar, error visible.

### 4.3 Exportación (`XivSpanish.TextureBuilder`)

`export [--upstream <FFXIV-Spanish>] [--game <ruta del juego>] [--out <FFXIV-Spanish-Textures>]`
(por defecto: repos hermanos y juego autodetectado):

1. Recorre `data/textures/psd/`; la ruta relativa es la ruta del juego.
2. Salta los `.psd` cuya huella ya figura en el manifiesto (exportación incremental).
3. Lee el composite aplanado. Sin composite: error claro, no se exporta.
4. Lee la textura original con Lumina: dimensiones, mipmaps y huella. Si el `.psd` no mide
   exactamente lo que la original, error.
5. Si existe la pareja pequeña en el juego y no hay `.psd` propio, reescala a la mitad (media 2×2
   en alfa premultiplicado). Si la pequeña no mide exactamente la mitad, error: exige `.psd` propio.
6. Codifica BC7 calidad equilibrada (BCnEncoder.Net, ya transitivo de Lumina), reutiliza la
   cabecera `.tex` original cambiando el formato, comprime con zstd-19.
7. Escribe `tex/…​.tex.zst`, elimina los huérfanos y regenera `manifest.json` ordenado por ruta.

El mantenedor revisa el diff y hace commit/push en el repo de datos a mano.

### 4.4 Cliente (compartido en `Pipeline`)

- `TextureCache`: directorio de `.tex.zst` verificados + copia del manifiesto aplicado. Descarga a
  fichero temporal, verifica huella, renombra. Reanudar = saltar lo que ya está y coincide.
- `TextureDownloader`: concurrencia baja (4), reintentos con espera creciente, cancelable,
  progreso por `IProgress<PipelineEvent>`.
- Inclusión en el mod: por cada entrada, se compara `vanillaSha256` con la textura del juego local;
  si coincide se descomprime al árbol, si no se omite y se registra.
- `PenumbraModTreeWriter`: grupo de opción «Texturas» en el mismo mod.
- Ubicación de la caché: datos de aplicación del usuario (patcher) y directorio de configuración
  del plugin (plugin). No se comparte entre ambos.

### 4.5 Plugin

- Huella de texturas separada en `BuildFingerprint`: cambio de texto no reescribe texturas y
  viceversa.
- Casilla ↔ opción de Penumbra sincronizadas en ambos sentidos, como las categorías.
- Aviso de reinicio solo cuando cambia texto; las texturas no lo exigen.
- Comprobación del manifiesto al cargar, sin temporizador periódico.

## 5. Tareas

Una tarea = un commit, con su id en el asunto.

### FFXIV-Spanish

| Id | Tarea | Hecho cuando |
| --- | --- | --- |
| T-S1 | Git LFS para `*.psd`; carpeta `data/textures/psd/`; `.gitattributes` | **Hecho** |
| T-S2 | `AGENTS.md`: excepción explícita para texturas recreadas; prohibido versionar `.tex` | Regla escrita |
| T-S3 | `data/translations/docs/TEXTURAS.md`: flujo de trabajo, «Maximizar compatibilidad», tamaños, lista de tipografías y sus licencias; el texto de las texturas sigue el canon del glosario | Documento enlazado desde `AGENTS.md` |
| T-S4 | Primer lote de `.psd` (rótulos de misión y similares) | Lote exportable sin errores |

### FFXIV-Spanish-Textures (nuevo)

| Id | Tarea | Hecho cuando |
| --- | --- | --- |
| T-D1 | Crear repo público, `README`, licencia y aviso legal | **Hecho y publicado**: `JadeArkadian/FFXIV-Spanish-Textures`, rama `main`. Falta elegir licencia |

### FFXIV-Spanish-Patcher

| Id | Tarea | Hecho cuando |
| --- | --- | --- |
| T-P1 | PoC del composite con un `.psd` real: transparencia y bordes correctos (ver R1) | **Hecho.** Lector propio (cabecera, tres bloques, PackBits) + deshacer la mezcla con blanco; error visible ≤ 1,7/255. Sin Magick.NET |
| T-P2 | `XivSpanish.TextureBuilder`: lectura de composite, validación de dimensiones, BC7, `.tex`, zstd | **Hecho.** Comando `export`; 258 texturas del lote de prueba exportadas (131,5 MiB → 32,0 MiB), 0 fallos. Falta verlas en juego (T-P11) |
| T-P3 | TextureBuilder: reescalado a la pareja pequeña + `.psd` propio opcional | **Hecho.** Media 2×2 ponderada por alfa; un `.psd` propio de la pequeña gana al reescalado |
| T-P4 | TextureBuilder: manifiesto, exportación incremental, borrado de huérfanos | **Hecho.** Modelo `TextureManifest` en `Pipeline` (lo compartirán los clientes); una fuente que falla conserva lo ya publicado |
| T-P5 | `Pipeline`: modelo de manifiesto, `TextureCache`, cálculo de delta, purga | **Hecho.** Tests de delta (añadida, cambiada, borrada), huella mala rechazada, índice corrupto, purga |
| T-P6 | `Pipeline`: `TextureDownloader` reanudable con verificación | **Hecho.** Tests con servidor falso: reintento, reanudación, huella mala, manifiesto desfasado, cancelación, esquema desconocido. Sin medir contra GitHub real (R2): el repo de datos aún no está publicado |
| T-P7 | `Pipeline`: inclusión en el árbol, grupo de opción, omisión por `vanillaSha256` | **Hecho.** `PatchRequest.TextureCachePath`; grupo «Texturas» (solo si hay texturas) en `files/textures/`; verificadores de árbol y de `.pmp` lo aceptan. El plugin aún no lo conoce (T-P9) |
| T-P8 | Patcher: sección «Texturas» (casilla, progreso, tamaño, purga, bloqueo de «Generar») | **Hecho.** Casilla apagada por defecto y sin persistir entre arranques; URL del repo de datos derivada del propietario de `RepositorySlug`. Falta probar contra el repo publicado |
| T-P9 | Plugin: sección equivalente, huella separada, sincronía con Penumbra, descarga al regenerar | **Hecho, probado en el juego.** Marcar la casilla solo consulta el manifiesto y muestra el tamaño pendiente; un cambio solo de texturas nunca arranca una regeneración automática (`TexturesPending`). Las texturas se descargan como primer paso de la regeneración (nunca en la carga temprana, que retiene el juego). `TextureSetId` en la huella. Tarjeta propia «Descarga de texturas»; casilla «Texturas» entre las categorías, visible solo si el mod instalado las lleva, sincronizada con la opción de Penumbra. Sin hacer: no reescribir texturas cuando solo cambia el texto |
| T-P10 | Docs: `DESIGN.md`, `AGENTS.md`, ambos FAQ, `PLUGIN.md`, `NOTICE.md`, `CHANGELOG.md` | **Hecho.** Pendiente de revisión humana del texto legal de `NOTICE.md` |
| T-P11 | Prueba de extremo a extremo en juego con el lote T-S4, en ambas resoluciones de interfaz | **Parte automática hecha; falta la del juego.** Ver «Prueba T-P11» |
| T-P12 | Diccionarios zstd compartidos por estilo (manifiesto esquema 2) | **Hecho.** Lote de prueba: 52,4 → 39,8 MiB (−24 %), un fichero por textura. Sin ver en el juego |

Orden: T-P1 primero (puede cambiar T-S3 y T-P2). Después T-S1..S3 y T-D1 en paralelo con
T-P2..P4; luego T-P5..P7; luego T-P8 y T-P9; T-S4 en cuanto exista T-P2; cierre con T-P10 y T-P11.

## 6. Riesgos abiertos

| Id | Riesgo | Cómo se cierra |
| --- | --- | --- |
| R1 | ~~Composite mezclado con blanco~~ | **Cerrado en T-P1.** Confirmado (Photocraft y Photoshop) y resuelto deshaciendo la mezcla. Queda por medir si el ruido de color en alfa casi cero afecta a BC7 |
| R2 | ~~Límite de tráfico de raw de GitHub~~ | **Medido** con el lote publicado (516 ficheros, 41,9 MiB): 1,0–1,6 s con el descargador real, ~660 peticiones/s a cuatro en paralelo, 0 fallos. Las peticiones no cuestan; solo cuentan los bytes. Sin medir el límite con miles de ficheros ni desde conexiones lentas. Paralelismo medido: sin latencia, de 4 a 8 baja de 0,76 a 0,44 s y 16 ya no aporta; con 100 ms de latencia simulada el tiempo es inversamente proporcional (14,5 s a 4, 8,0 s a 8, 4,4 s a 16). Queda en 8 por defecto, configurable. HTTP/2 descartado: 10–20 % más lento contra raw de GitHub |
| R3 | Peso de los `.psd` en LFS: ~4 MB cada uno (Photocraft no comprime las capas); 256 rótulos = 1,1 GB | Vigilar; para lotes generados en masa cabe versionar solo la receta (plantilla + lista de textos + fuente + script) |
| R4 | El historial del repo de datos crece con cada revisión | Aislado; se puede reescribir sin tocar código |
| R5 | Ratios de compresión medidos sobre originales en inglés, no sobre texturas traducidas | Medir con T-S4 |
| R6 | ~3,5 GiB instalados a alcance total | Mostrar tamaño antes de marcar la casilla |
| R7 | Nitidez del reescalado automático en texto pequeño | Revisar con T-S4; `.psd` propio donde falle |
| R8 | ~~Nombre del repo de datos~~ | **Cerrado**: `FFXIV-Spanish-Textures`, mismo propietario que el Patcher; la URL de los clientes ya apunta ahí |

## 7. Fuera de alcance

- Texturas fuera de `ui/` (escenarios, modelos).
- Selección de texturas por categoría o expansión: una sola casilla.
- Conversión de `.psd` en la máquina del usuario.
- Caché compartida entre patcher y plugin.

## Prueba T-P11

### Parte automática (hecha, 2026-12-02)

Repositorio de texturas local servido por HTTP, descargador y pipeline reales, instalación real
del juego (2026.11.25.0000.0000):

- Descarga: 682 texturas y 1 diccionario, 39,8 MiB, en 1,2 s. Segunda pasada: solo el manifiesto.
- Mod generado con sus dos grupos: «Categorías de traducción» (10 opciones) y «Texturas» (1).
- Las 682 texturas del mod (341 de alta, 341 de baja) comprobadas una a una contra la original del
  juego: formato BC7, mismas dimensiones y mipmaps, tamaño exacto. 0 omitidas.
- El `.pmp` pesa 94 MiB; las texturas ocupan 216 MiB ya descomprimidas.

No cubre nada de lo que solo se ve jugando.

### Parte en el juego (pendiente)

Antes: plugin recompilado desde esta rama y `FFXIV-Spanish-Textures` subido a GitHub.

Plugin:

- [ ] Con la casilla sin marcar no aparece «Texturas» entre las categorías y no se descarga nada.
- [ ] Al marcarla se muestra «Descarga pendiente: N texturas (X MB)» y no arranca ninguna
      regeneración ni descarga.
- [ ] «Regenerar traducción» descarga y luego genera; el progreso se ve en la tarjeta de estado.
- [ ] Tras regenerar aparece la casilla «Texturas» entre las categorías, marcada.
- [ ] Una segunda regeneración no descarga nada.
- [ ] Desmarcar «Texturas» en las categorías devuelve los rótulos originales; marcarla los trae de
      vuelta. Cambiarla en Penumbra mueve la casilla del plugin.
- [ ] «Vaciar caché de texturas» desmarca la opción y el botón desaparece.

Rótulos, con la interfaz en resolución alta y repetido en resolución estándar:

- [ ] Zona con nombre traducido: «Nueva Gridania».
- [ ] Zona con nombre invariable: «Kugane» o «Sastasha».
- [ ] Duty de nombre largo (estrechado): alguno de los 51 marcados `squeeze` en
      `banner-text.tsv`.
- [ ] Duty de cuerpo reducido: alguno de los 26 marcados `small`.
- [ ] W y G con la forma del juego; A con rombo; cifras de estilo antiguo.
- [ ] Sin borde, halo cortado ni recuadro alrededor del rótulo.
- [ ] En resolución estándar el texto pequeño sigue siendo legible (riesgo R7).

Patcher:

- [ ] Con la casilla marcada, «Crear traducción para Penumbra» descarga y genera; el `.pmp`
      importado en Penumbra muestra la opción «Texturas traducidas».
- [ ] Sin conexión, la generación falla con un mensaje claro y no produce un mod sin texturas.
