using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>
    /// Exceptions by the prefab name of the engine, read from a JSON file next to the mod's DLL.
    /// The game data of these trains does not tell how many driver's cabs they have.
    /// </summary>
    public static class TrainTypeExceptions
    {
        public const string FileName = "cs2-train-type-exceptions.json";

        private static HashSet<string> s_NeverTurned = new HashSet<string>(StringComparer.Ordinal);
        private static HashSet<string> s_AlwaysTurned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>False until a list was read. Without it, trains with a cab at both ends would be turned by mistake.</summary>
        public static bool IsLoaded { get; private set; }

        /// <summary>Changes with every list that was read, so that answers kept elsewhere can be dropped.</summary>
        public static int Revision { get; private set; }

        public static int NeverTurnedCount => s_NeverTurned.Count;

        public static int AlwaysTurnedCount => s_AlwaysTurned.Count;

        public static bool IsNeverTurned(string engineName) => s_NeverTurned.Contains(engineName);

        /// <summary>Turned although the mod leaves such trains alone by default. "Never" wins over "always".</summary>
        public static bool IsAlwaysTurned(string engineName) => s_AlwaysTurned.Contains(engineName) && !s_NeverTurned.Contains(engineName);

        /// <summary>Names that stand in both lists by mistake.</summary>
        public static List<string> NamesInBothLists()
        {
            var names = new List<string>();
            foreach (string name in s_AlwaysTurned)
                if (s_NeverTurned.Contains(name))
                    names.Add(name);
            return names;
        }

        /// <summary>Reads the whole file or throws. After an error the list read before stays in use.</summary>
        public static void Load(string path)
        {
            JObject root = JObject.Parse(File.ReadAllText(path));
            HashSet<string> neverTurned = ReadNames(root, "neverTurn");
            HashSet<string> alwaysTurned = ReadNames(root, "alwaysTurn");
            s_NeverTurned = neverTurned;
            s_AlwaysTurned = alwaysTurned;
            IsLoaded = true;
            Revision++;
        }

        private static HashSet<string> ReadNames(JObject root, string section)
        {
            if (!(root[section] is JArray entries))
                throw new InvalidDataException("\"" + section + "\" is missing or is not a list");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JToken entry in entries)
            {
                if (entry.Type == JTokenType.Comment)
                    continue;
                if (entry.Type != JTokenType.String)
                    throw new InvalidDataException("\"" + section + "\" contains something that is not a name: " + entry);
                names.Add((string)entry);
            }
            return names;
        }
    }
}
