# data/translations

La traducción que se embebe en el ejecutable.

- **`data/translations.dat`** (versionado): blob Zstandard con las filas **empaquetables**
  (`status ∈ {approved, gold}` + target no vacío + sourceKey completo); las demás no se aplican y se
  excluyen. Además cada fila está **proyectada** a lo que el runtime lee (la huella de `source`,
  `target`, `status`, `sourceKey`); los metadatos de procedencia (`hash`, `id`, `category`,
  `notes`…) se omiten.
  **No contiene el texto inglés**: de cada `source` solo guarda una huella de 6 bytes (los primeros
  48 bits de su SHA-256). El patcher lee el texto del juego instalado y aplica la traducción
  cuando la huella de la columna coincide. Por dentro: cabecera `XSB2`, número de filas, una huella
  por fila y después una línea JSON por fila en el mismo orden.
  Se comprime con **Zstandard** (nivel 19; .NET lo lee mediante `ZstdSharp.Port`). Es la **fuente de registro**
  compacta que este repo distribuye y que la App embebe como recurso. Tamaño actual: ~19,5 MiB
  (`20418145` bytes el 2026-12-04; con el texto inglés eran ~29,9 MiB).
  Este fichero vive en **Git LFS** (`*.dat filter=lfs`) porque se regenera al menos una vez por
  release y su historial binario crecería rápido dentro del repo normal. Cualquier workflow o clon
  que vaya a compilar/publicar debe traer el objeto LFS real (`actions/checkout` con `lfs: true`, o
  `git lfs pull` localmente). Si se embebe el puntero LFS de texto en vez del blob real,
  `DecompressionStream` fallará con datos inválidos al cargar traducciones.
- **`data/recommended-game-version.txt`** (versionado): versión de FFXIV asociada al blob/release.
  La App la embebe como recurso y avisa si la instalación local (`ffxivgame.ver`) no coincide. Valor
  actual: `2026.06.18.0000.0000`.
- **`data/translations/jsonl/`** (NO versionado, en `.gitignore`): el corpus crudo (~60 MB, un
  fichero por sheet). Se sincroniza localmente desde el repo upstream **FFXIV-Spanish** solo para
  poder regenerar el blob. Su historial línea-a-línea vive en upstream.

Flujo:

```
upstream FFXIV-Spanish/data/translations/jsonl
  -> XivSpanish.BlobBuilder sync   (copia local del corpus crudo, git-ignored)
  -> XivSpanish.BlobBuilder build  (filtra approved+gold, cambia source por su huella y comprime Zstandard)
  -> data/translations.dat + data/recommended-game-version.txt
  -> EmbeddedResource en FFXIVSpanishPatcher.Plugin
  -> publish
```

Atajo: `dotnet run --project tools/XivSpanish.BlobBuilder -- sync --build` hace ambos pasos. Actualizar
la traducción = re-correr esto + re-publicar (el plugin vuelve a embeber el blob nuevo). CI (F7) no
reconstruye el blob: usa `data/translations.dat` y `data/recommended-game-version.txt` ya versionados.
Por eso CI/release deben hacer checkout con LFS habilitado.
