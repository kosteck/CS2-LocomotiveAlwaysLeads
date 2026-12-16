using System;
using System.Collections.Generic;
using System.IO;
using Colossal.IO.AssetDatabase;
using Colossal.Localization;
using Colossal.Logging;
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
                Log.Info("Version 1.0.1. Mode: " + m_Settings.Mode);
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

        /// <summary>Also called by the button in the options. Never throws.</summary>
        internal void ReloadExceptions()
        {
            try
            {
                if (m_ExceptionsPath == null)
                    throw new FileNotFoundException("the folder of the mod is unknown");
                TrainTypeExceptions.Load(m_ExceptionsPath);
                m_Settings.ExceptionsError = null;
                Log.Info("EXCEPTIONS | never turned " + TrainTypeExceptions.NeverTurnedCount + ", always turned "
                    + TrainTypeExceptions.AlwaysTurnedCount + " | " + m_ExceptionsPath);
                foreach (string name in TrainTypeExceptions.NamesInBothLists())
                    Log.Warn("EXCEPTIONS | " + name + " is in both lists, so it is not turned");
            }
            catch (Exception e)
            {
                m_Settings.ExceptionsError = e.Message;
                Log.Warn("EXCEPTIONS | " + (TrainTypeExceptions.IsLoaded ? "not read, the previous list stays in use" : "not read, no train is turned")
                    + " | " + m_ExceptionsPath + " | " + e.Message);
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
