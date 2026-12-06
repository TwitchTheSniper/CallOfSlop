namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Sized module sockets on the press (Sean 2026-12-02: "feeding different size stocks to make the sockets", no Assembler): a Module Socket,
/// Plug or Stand whose footprint is its plate blank's across by its length, in 10 cm steps (Pressed.ModuleRefusal), built by the socket
/// generator itself (ModuleSocketParts.SizedText, a "module" body: Pressed.BuildModule). Never Auto's: an order or the Pattern setting picks
/// one. Appended after the stockpile's (a Press saves its Pattern setting as 1 + the pattern's place: never insert).
/// </summary>
public sealed partial class PressParts
{
    /// <summary>Pattern id, like part, label.</summary>
    internal static readonly (string Id, string Like, string Label)[] SocketPatterns =
    [
        ("modsocket", "Module Socket 1x1", "module socket"),
        ("modplug", "Module Plug 1x1", "module plug"),
        ("modstand", "Module Stand 1x1", "module stand"),
        // (round ones of any diameter, the blank's across = its length: the Dynamic Engine's socket, Sean 2026-12-06; appended, never inserted)
        ("roundsocket", "Round Module Socket 1 m", "round module socket"),
        ("roundplug", "Round Module Plug 1 m", "round module plug"),
        ("roundstand", "Round Module Stand 1 m", "round module stand"),
    ];

    /// <summary>The Plate die's sized sockets, to append at the end of its list.</summary>
    private static IEnumerable<object?> SocketDie(string die) =>
        die != "plate" ? [] : SocketPatterns.Select(b =>
        {
            var p = Pattern(b.Id, b.Like, b.Label, "plate 100x10x100 steel", auto: false);
            p["body"] = "module";
            p["dieFeatures"] = false;
            return (object?)p;
        });
}
