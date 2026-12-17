using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>One file with exceptions: prefab names of engines that are never turned and that are always turned.</summary>
    public sealed class TrainTypeExceptionList
    {
        private HashSet<string> m_NeverTurned = new HashSet<string>(StringComparer.Ordinal);
        private HashSet<string> m_AlwaysTurned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>False until a file was read.</summary>
        public bool IsLoaded { get; private set; }

        /// <summary>Counts the files that were read.</summary>
        public int Revision { get; private set; }

        public int NeverTurnedCount => m_NeverTurned.Count;

        public int AlwaysTurnedCount => m_AlwaysTurned.Count;

        public bool IsNeverTurned(string engineName) => m_NeverTurned.Contains(engineName);

        /// <summary>"Never" wins over "always" in the same file.</summary>
        public bool IsAlwaysTurned(string engineName) => m_AlwaysTurned.Contains(engineName) && !m_NeverTurned.Contains(engineName);

        /// <summary>Names that stand in both sections by mistake.</summary>
        public List<string> NamesInBothSections()
        {
            var names = new List<string>();
            foreach (string name in m_AlwaysTurned)
                if (m_NeverTurned.Contains(name))
                    names.Add(name);
            return names;
        }

        /// <summary>Reads the whole file or throws. After an error the list read before stays in use.</summary>
        public void Load(string path)
        {
            JObject root = JObject.Parse(File.ReadAllText(path));
            HashSet<string> neverTurned = ReadNames(root, "neverTurn");
            HashSet<string> alwaysTurned = ReadNames(root, "alwaysTurn");
            m_NeverTurned = neverTurned;
            m_AlwaysTurned = alwaysTurned;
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

    /// <summary>
    /// Exceptions by the prefab name of the engine. The game data of these trains does not tell how many driver's cabs they have.
    /// There are two lists: the mod's own next to its DLL, which an update replaces, and the player's, which the mod only creates.
    /// For a type in both, the player's list decides.
    /// </summary>
    public static class TrainTypeExceptions
    {
        public const string FileName = "cs2-train-type-exceptions.json";
        public const string PlayerFileName = "cs2-my-train-type-exceptions.json";

        private const string kNewPlayerFile = @"// Your own exceptions for the mod Locomotive Always Leads. An update of the mod does not change this file.
// For a type that is also in the mod's own list, this file decides.
//
// Write the exact prefab name of the engine, in quotation marks, with a comma between two names:
//   ""neverTurn"": [ ""FirstEngineName"", ""SecondEngineName"" ],
// The mod writes the name of every engine type it sees to its log, Logs/CS2LocomotiveAlwaysLeads.log, in the lines TRAIN TYPE.
// After a change, press the button that reloads the lists in the mod's options, or restart the game.
{
  // Never turned, for example a train with a driver's cab at both ends that the mod turns by mistake.
  ""neverTurn"": [],

  // Turned although the mod leaves them alone by default: single cars, metro trains with an engine at one end, or types from the mod's own list.
  ""alwaysTurn"": []
}
";

        public static readonly TrainTypeExceptionList Mod = new TrainTypeExceptionList();
        public static readonly TrainTypeExceptionList Player = new TrainTypeExceptionList();

        /// <summary>False until the mod's own list was read. Without it, trains with a cab at both ends would be turned by mistake.</summary>
        public static bool IsLoaded => Mod.IsLoaded;

        /// <summary>Changes with every list that was read, so that answers kept elsewhere can be dropped.</summary>
        public static int Revision => Mod.Revision + Player.Revision;

        public static bool IsNeverTurned(string engineName)
        {
            return Player.IsNeverTurned(engineName) || Mod.IsNeverTurned(engineName) && !Player.IsAlwaysTurned(engineName);
        }

        /// <summary>Turned although the mod leaves such trains alone by default.</summary>
        public static bool IsAlwaysTurned(string engineName)
        {
            return Player.IsAlwaysTurned(engineName) || Mod.IsAlwaysTurned(engineName) && !Player.IsNeverTurned(engineName);
        }

        /// <summary>Writes an empty list with instructions if the player has none. Never touches an existing file.</summary>
        public static void CreatePlayerFile(string path)
        {
            if (File.Exists(path))
                return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, kNewPlayerFile.Replace("\r\n", "\n"));
        }
    }
}
