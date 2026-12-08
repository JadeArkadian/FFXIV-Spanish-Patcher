# Vendored code

vendor/ was seeded once from the upstream FFXIV-Spanish repository (commit
`cee6a575978ab1dcdc34b60b5a091edcceffcf5f`, 2026-06-16). Since 2026-12-08 part of it is kept
byte-identical in both repositories again; the rest differs on purpose.

## Shared: the SeString and EXD engine

Every `.cs` file of `vendor/XivSpanish.GameData`, plus
`vendor/XivSpanish.Core/Translation/SourceFingerprint.cs`, is the same file as its counterpart
under `src/` in FFXIV-Spanish.

They are synchronised by hand: a change to one of them is copied to the other repository in
the same piece of work. There is no script.

FFXIV-Spanish has more files in that project (`ExhLayout`, `RawSheetStringReader`, `RootExl`,
`SeStringIfBranchInspector`, `SheetSchemaSignature`): they serve its extraction tools and are not
needed here. Both project files reference the same package versions.

## Not shared, on purpose

- **`XivSpanish.Core` (other than `SourceFingerprint`).** Here `TranslationEntry` is the row of
  the shipped blob: a source fingerprint, target, status and source key, nothing else, because
  700,000 of them are loaded inside the game. In FFXIV-Spanish it is the row of the corpus, with
  its source text, id, hash, speaker, translator, reviewer and notes, and its JSON form is
  committed data. One class cannot be both.
- **`XivSpanish.Packaging`.** It is built on that row type, so it follows it. Its counterpart is
  `tools/XivSpanish.Packager` in FFXIV-Spanish.
