using System.Globalization;

namespace SonarEQ
{
    internal static class L
    {
        // Use the UI language from the main thread even when reporting from a worker.
        static readonly bool chinese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh";
        public static string T(string zh, string en) { return chinese ? zh : en; }
    }
}
