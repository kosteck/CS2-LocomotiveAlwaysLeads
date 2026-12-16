using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;

namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>
    /// Texts of the options, one file per language in src/Localization, built into the DLL. The name of the file is the game's
    /// name of the language. The game itself shows the English text where a language or a single text is missing.
    /// </summary>
    internal static class OptionTexts
    {
        public const string FallbackLanguage = "en-US";
        private const string kPrefix = "Localization.";
        private const string kSuffix = ".json";

        /// <summary>Language, then name of the text, then text.</summary>
        public static Dictionary<string, Dictionary<string, string>> Load()
        {
            var languages = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            Assembly assembly = typeof(OptionTexts).Assembly;
            foreach (string resource in assembly.GetManifestResourceNames())
            {
                if (!resource.StartsWith(kPrefix, StringComparison.Ordinal) || !resource.EndsWith(kSuffix, StringComparison.Ordinal))
                    continue;
                string language = resource.Substring(kPrefix.Length, resource.Length - kPrefix.Length - kSuffix.Length);
                using (var reader = new StreamReader(assembly.GetManifestResourceStream(resource)))
                    languages[language] = JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd());
            }
            return languages;
        }
    }
}
