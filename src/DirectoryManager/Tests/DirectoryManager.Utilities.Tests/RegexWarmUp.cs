using System.Runtime.CompilerServices;
using DirectoryManager.Utilities.Helpers;

namespace DirectoryManager.Utilities.Tests
{
    /// <summary>
    /// The text helpers give their regexes short match timeouts (100-250 ms) and fail safe on a
    /// timeout (no links rendered / "contains a link"). The very first match on a cold host while the
    /// deploy runs every test project at once can exceed that, which made ordinary-text tests fail at
    /// random. Run each helper once before any test so the tests check output, not cold-start speed.
    /// </summary>
    internal static class RegexWarmUp
    {
        [ModuleInitializer]
        internal static void Run()
        {
            for (var i = 0; i < 3; i++)
            {
                StringHelpers.ContainsHyperlink("warm up v0.18.3 sent 1.5 XMR example.org");
                StringHelpers.RenderBodyWithLinksHtml("warm up https://example.org mail a.b%c@example.org", "multi-line-text", ugcContent: true);
                StringHelpers.RenderContactFieldHtml("warm up @handle https://example.org a@example.org", "contact");
            }
        }
    }
}
