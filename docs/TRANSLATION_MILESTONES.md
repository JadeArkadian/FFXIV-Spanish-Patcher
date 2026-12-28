# Editar los hitos de traducción

Los hitos que muestra la ventana del plugin salen de:

```text
data/translation-milestones.md
```

No hay que modificar C# para actualizar su contenido.

## Sintaxis admitida

- encabezados con `#`;
- párrafos;
- `**negrita**`, `*cursiva*` y `~~tachado~~`;
- listas ordenadas y sin ordenar;
- citas con `>`;
- código en línea y bloques de código;
- separadores `---`;
- tablas Markdown;
- enlaces absolutos `https://` o `http://`.

Por seguridad, no se admiten HTML, imágenes Markdown, rutas locales ni otros esquemas de enlace. El
plugin dibuja el contenido con ImGui, sin navegador incrustado.

## Procedimiento

1. Editar `data/translation-milestones.md`.
2. Ejecutar:

   ```bash
   dotnet test --project tests/FFXIVSpanishPatcher.Plugin.Tests
   ```

3. Abrir los hitos en la ventana del plugin.
4. Comprobar tablas, listas, enlaces y scroll.

Los tests fallan si el fichero falta, está vacío o usa sintaxis no admitida. Si aun así no pudiera
leerse, el plugin muestra un texto de reserva.
