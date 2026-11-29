using System.Reflection;

namespace CallOfSlop;

public static partial class SelfTest
{
    /// <summary>
    /// The shader sources without a GPU (Source/Render/RenderCaps.cs, docs/render/OPENGL46.md): every shader source in
    /// the game starts with the one version line the prelude follows, and comes out with the prelude in front; a source
    /// without it is refused; no source still has a 4.1 branch; the experiment flags parse.
    /// </summary>
    private static void CheckGl46()
    {
        // ---- Every shader source ---------------------------------------------------------------------------------
        var sources = new List<(string Name, string Src)>();
        foreach (var t in typeof(RenderCaps).Assembly.GetTypes())
        {
            if (t.ContainsGenericParameters)
                continue;
            foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (f.FieldType != typeof(string) || !(f.IsLiteral || f.IsInitOnly))
                    continue;
                var v = f.IsLiteral ? f.GetRawConstantValue() as string : t.Namespace == "CallOfSlop" && t.FullName!.Contains("Renderer") || t.Name is "SightLens" or "Renderer" ? f.GetValue(null) as string : null;
                if (v != null && v.Contains("void main()") && v.Contains("#version")) // (a body pasted after another source, like SkyRenderer.FragmentBody, has none)
                    sources.Add(($"{t.Name}.{f.Name}", v));
            }
        }
        if (sources.Count < 20)
            Fail($"found only {sources.Count} shader sources by reflection (expected every renderer's, 20+)");
        foreach (var (name, src) in sources)
        {
            if (!src.StartsWith(RenderCaps.SourceVersion + "\n", StringComparison.Ordinal) && !src.StartsWith(RenderCaps.SourceVersion + "\r\n", StringComparison.Ordinal))
                Fail($"{name}: a shader source must start with \"{RenderCaps.SourceVersion}\" on its own line (RenderCaps.Glsl swaps it)");
            if (src.Split("#version").Length != 2)
                Fail($"{name}: exactly one #version line");
            var made = RenderCaps.Glsl(src);
            if (!made.StartsWith(RenderCaps.Prelude, StringComparison.Ordinal) || made.Split("#version").Length != 2
                || !made.EndsWith(src[(src.IndexOf('\n') + 1)..], StringComparison.Ordinal))
                Fail($"{name}: the prelude came out wrong: \"{made[..made.IndexOf('\n')]}\"");
            if (src.Contains("GL46"))
                Fail($"{name}: still names GL46 (there is one tier since 2026-11-29: drop the #if)");
        }
        var refused = false;
        try { RenderCaps.Glsl("#version 330 core\nvoid main() {}"); }
        catch (InvalidOperationException) { refused = true; }
        if (!refused)
            Fail("a shader source with another #version line should be refused");

        // ---- Flags --------------------------------------------------------------------------------------------------
        if (RenderCaps.Active("persistent") || RenderCaps.Active("bar"))
            Fail("experiment defaults: persistent off (measured as noise), unknown names off");
        RenderCaps.ReadArgs(new[] { "--gl-no=persistent , foo", "--gl-on=persistent,bar", "--selftest" });
        if (!RenderCaps.Active("persistent") || RenderCaps.Active("foo") || !RenderCaps.Active("bar"))
            Fail("--gl-no= should turn the named experiments off and --gl-on= on, the later flag winning, and nothing else");
        foreach (var n in new[] { "persistent", "foo", "bar" })
            RenderCaps.Force(n, null);
        if (RenderCaps.Active("persistent") || RenderCaps.Ready)
            Fail("Force(name, null) should give an experiment its default back, and a headless run has no context");
        Line($"  gl46: {sources.Count} shader sources, each with the 4.6 prelude and no 4.1 branch; flags --gl-on= / --gl-no= parsed");
    }
}
