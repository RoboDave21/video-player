using System.Globalization;

namespace Luma;
/// <summary>Tiny two-language helper: German on a German Windows, English everywhere else.</summary>
internal static class Loc
{
    public static bool German { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";
    public static string T(string english, string german) => German ? german : english;
}