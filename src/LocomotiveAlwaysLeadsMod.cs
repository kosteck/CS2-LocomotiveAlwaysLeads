using System;
using System.Collections.Generic;
using System.IO;
using Colossal;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using Colossal.Logging;
using Colossal.PSI.Environment;
using Game;
using Game.Modding;
using Game.SceneFlow;
using Game.Simulation;

namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>Turns trains and trams that are about to leave with their only engine at the rear, and logs new train types and problems.</summary>
    public sealed class LocomotiveAlwaysLeadsMod : IMod
    {
        public static readonly ILog Log = LogManager.GetLogger(nameof(CS2LocomotiveAlwaysLeads)).SetShowsErrorsInUI(false);

        private LocomotiveAlwaysLeadsSettings m_Settings;
        private string m_ExceptionsPath;

        private static string PlayerExceptionsPath => Path.Combine(EnvPath.kUserDataPath, "ModsData", nameof(CS2LocomotiveAlwaysLeads), TrainTypeExceptions.PlayerFileName);

        public void OnLoad(UpdateSystem updateSystem)
        {
            try
            {
                m_Settings = new LocomotiveAlwaysLeadsSettings(this);
                m_Settings.RegisterInOptionsUI();
                AddOptionTexts();
                AssetDatabase.global.LoadSettings(nameof(CS2LocomotiveAlwaysLeads), m_Settings, new LocomotiveAlwaysLeadsSettings(this));

                RegisterSystems(updateSystem);
                LocomotiveAlwaysLeadsSettings settings = m_Settings;
                TrainDepartureSystem departures = updateSystem.World.GetExistingSystemManaged<TrainDepartureSystem>();
                settings.IsSwitchedOff = () => !departures.Enabled;
                departures.Mode = () => TrainTypeExceptions.IsLoaded ? settings.Mode : TrainTurnMode.Off;
                Log.Info("Version 1.1.0. Mode: " + m_Settings.Mode);
                if (GameManager.instance.modManager.TryGetExecutableAsset(this, out ExecutableAsset asset))
                    m_ExceptionsPath = Path.Combine(Path.GetDirectoryName(asset.path), TrainTypeExceptions.FileName);
                ReloadExceptions();
            }
            catch (Exception e)
            {
                Log.Error(e, "The mod could not start; the game is not affected");
            }
        }

        private void AddOptionTexts()
        {
            LocalizationManager localization = GameManager.instance.localizationManager;
            Dictionary<string, string> ids = m_Settings.TextIds();
            foreach (KeyValuePair<string, Dictionary<string, string>> language in OptionTexts.Load())
            {
                var texts = new Dictionary<string, string>();
                foreach (KeyValuePair<string, string> text in language.Value)
                    if (ids.TryGetValue(text.Key, out string id))
                        texts[id] = text.Value;
                localization.AddSource(language.Key, new MemorySource(texts));
            }
        }

        /// <summary>Reads both lists. Also called by the button in the options. Never throws.</summary>
        internal void ReloadExceptions()
        {
            m_Settings.ExceptionsError = Read(TrainTypeExceptions.Mod, "mod's list", m_ExceptionsPath, "no train is turned");
            string error = null;
            try
            {
                TrainTypeExceptions.CreatePlayerFile(PlayerExceptionsPath);
            }
            catch (Exception e)
            {
                error = e.Message;
                Log.Warn("EXCEPTIONS | player's list | could not be created | " + PlayerExceptionsPath + " | " + e.Message);
            }
            m_Settings.PlayerExceptionsError = error ?? Read(TrainTypeExceptions.Player, "player's list", PlayerExceptionsPath, "only the mod's list is used");
        }

        /// <summary>Returns null, or why the file could not be read.</summary>
        private static string Read(TrainTypeExceptionList list, string name, string path, string withoutList)
        {
            try
            {
                if (path == null)
                    throw new FileNotFoundException("the folder of the mod is unknown");
                list.Load(path);
                Log.Info("EXCEPTIONS | " + name + " | never turned " + list.NeverTurnedCount + ", always turned " + list.AlwaysTurnedCount + " | " + path);
                foreach (string engine in list.NamesInBothSections())
                    Log.Warn("EXCEPTIONS | " + name + " | " + engine + " is in both sections, so it is not turned");
                return null;
            }
            catch (Exception e)
            {
                Log.Warn("EXCEPTIONS | " + name + " | not read, " + (list.IsLoaded ? "the previous list stays in use" : withoutList) + " | " + path + " | " + e.Message);
                return e.Message;
            }
        }

        /// <summary>Called by the button in the options. Never throws.</summary>
        internal void OpenPlayerExceptionsFolder()
        {
            try
            {
                TrainTypeExceptions.CreatePlayerFile(PlayerExceptionsPath);
                RemoteProcess.OpenFolder(Path.GetDirectoryName(PlayerExceptionsPath));
            }
            catch (Exception e)
            {
                Log.Warn("EXCEPTIONS | the folder could not be opened | " + PlayerExceptionsPath + " | " + e.Message);
            }
        }

        internal static void RegisterSystems(UpdateSystem updateSystem)
        {
            updateSystem.UpdateBefore<TrainOrderSnapshotSystem, TransportTrainAISystem>(SystemUpdatePhase.GameSimulation);
            updateSystem.UpdateAfter<TrainDepartureSystem, TransportTrainAISystem>(SystemUpdatePhase.GameSimulation);
        }

        public void OnDispose()
        {
            m_Settings?.UnregisterInOptionsUI();
            m_Settings = null;
        }
    }
}
