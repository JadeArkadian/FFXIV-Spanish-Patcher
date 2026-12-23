# Shared with FFXIV-Spanish

This project reads and writes the game's texts. FFXIV-Spanish extracts and validates the corpus with
the same code. If the two repositories read a text differently, its fingerprint stops matching and its
translation is left out without an error.

A change to a file here is copied to the other repository in the same piece of work, by hand. There
is no script.

Every `.cs` file is identical in both, under `src/XivSpanish.GameData` there too, except:

- `SourceFingerprint.cs` and `StringColumnFieldNames.cs`: identical, but in `src/XivSpanish.Core`
  there. That is why their namespace is `XivSpanish.Translation`.
- `SeStringTokenizer.cs`: the token names and delimiters are the same. There it also has the older
  flat tokenizer, which its corpus migration needs together with `SeStringParser.cs`.

FFXIV-Spanish has more files in that project, for its own tools. Both project files reference the
same package versions.
