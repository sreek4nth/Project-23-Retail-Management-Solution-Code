using System.Reflection;

namespace BoutiquePOS.API;

// W7-0 (W7-03 "deployed identity at the cutover SHA"; release gate G-03): the source revision this server was built from.
// Locally the .NET SDK adds the Git commit to the informational version ("1.0.0+<sha>"); the container build passes it
// as SOURCE_REVISION (no .git in the build context). Anything that is not a hex commit id reads "unknown".
public static class BuildInfo
{
    public static string Revision { get; } = Read();

    private static string Read()
    {
        var info = typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
        var plus = info.IndexOf('+');
        var revision = plus >= 0 ? info[(plus + 1)..].Trim() : string.Empty;
        return revision.Length is >= 7 and <= 64 && revision.All(Uri.IsHexDigit) ? revision.ToLowerInvariant() : "unknown";
    }
}
