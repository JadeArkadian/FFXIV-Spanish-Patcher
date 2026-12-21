using FFXIVSpanishPatcher.Pipeline;

namespace FFXIVSpanishPatcher.App.Services;

/// <summary>Curated presentation metadata for one advanced-panel category, keyed by the pipeline's
/// stable Penumbra option domain. The detailed tooltip remains UI-owned; names and order are shared
/// with the package writer.</summary>
public sealed record CategoryInfo(string Domain, string Label, string Tooltip);

/// <summary>
/// The UI catalog enriches the package catalog with longer tooltips. Every emitted option is visible
/// here, so defaults in the patcher and checkboxes in Penumbra always refer to the same nine domains.
/// </summary>
public static class CategoryCatalog
{
    public static IReadOnlyList<CategoryInfo> All { get; } =
    [
        new(TranslationCategoryCatalog.All[0].Domain, TranslationCategoryCatalog.All[0].DisplayName,
            "Texto de misiones: títulos, objetivos y diálogos de quest/NPC, cinemáticas, FATEs y misiones de localización (Quest, DefaultTalk, CustomTalk, NpcYell, Journal*, CutsceneName, Fate, Leve)."),
        new(TranslationCategoryCatalog.All[1].Domain, TranslationCategoryCatalog.All[1].DisplayName,
            "Lugares y contenido: zonas, lugares, mazmorras, combates, ruletas, clima y facciones (PlaceName, Aetheryte, ContentFinderCondition, ContentRoulette, Weather…)."),
        new(TranslationCategoryCatalog.All[2].Domain, TranslationCategoryCatalog.All[2].DisplayName,
            "Nombres de personajes, enemigos y objetos del mundo (ENpcResident, BNpcName, EObjName, MonsterNote…)."),
        new(TranslationCategoryCatalog.All[3].Domain, TranslationCategoryCatalog.All[3].DisplayName,
            "Nombres de clases y jobs y sus categorías (ClassJob, ClassJobCategory). Desmárcala para dejar los nombres de clase/job en inglés."),
        new(TranslationCategoryCatalog.All[4].Domain, TranslationCategoryCatalog.All[4].DisplayName,
            "Acciones de combate y artesanía, rasgos, estados y mascotas (Action, ActionTransient, Trait, Status, CraftAction, Pet…)."),
        new(TranslationCategoryCatalog.All[5].Domain, TranslationCategoryCatalog.All[5].DisplayName,
            "Objetos del inventario y objetos clave, con sus descripciones, incl. categorías de UI, pesca/recolección y mazmorras profundas (Item, EventItem, ItemUICategory, FishParameter…)."),
        new(TranslationCategoryCatalog.All[6].Domain, TranslationCategoryCatalog.All[6].DisplayName,
            "Monturas, acompañantes, adornos, rollos de Orchestrion y cartas de Triple Triad (Mount, Companion, Ornament, Orchestrion, TripleTriadCard…)."),
        new(TranslationCategoryCatalog.All[7].Domain, TranslationCategoryCatalog.All[7].DisplayName,
            "Nombres y descripciones de logros y sus categorías (Achievement, AchievementCategory)."),
        new(TranslationCategoryCatalog.All[8].Domain, TranslationCategoryCatalog.All[8].DisplayName,
            "Texto de la interfaz: menús, comandos, registro, títulos, razas, emotes, ayuda/tutoriales y mensajes del sistema (Addon, Lobby, TextCommand, LogMessage, Title, Emote, HowTo…)."),
    ];
}
