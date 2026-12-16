using System.Collections.Generic;
using System.Globalization;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.SceneFlow;
using Game.Settings;

namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>The mod's page in the game's options. Kept in the game's settings folder, never in a save.</summary>
    [FileLocation("ModsSettings/" + nameof(CS2LocomotiveAlwaysLeads) + "/" + nameof(CS2LocomotiveAlwaysLeads))]
    public sealed class LocomotiveAlwaysLeadsSettings : ModSetting
    {
        private const string kStatusValueId = nameof(CS2LocomotiveAlwaysLeads) + ".ExceptionsStatusValue";

        private readonly LocomotiveAlwaysLeadsMod m_Mod;

        public LocomotiveAlwaysLeadsSettings(IMod mod) : base(mod)
        {
            m_Mod = mod as LocomotiveAlwaysLeadsMod;
            SetDefaults();
        }

        public TrainTurnMode Mode { get; set; }

        [SettingsUIButton]
        public bool ReloadExceptions
        {
            set { m_Mod?.ReloadExceptions(); }
        }

        /// <summary>Shown as text: the size of the list, or why the file could not be read.</summary>
        public string ExceptionsStatus => ExceptionsError != null
            ? "! " + ExceptionsError
            : StatusText();

        internal string ExceptionsError;

        public override void SetDefaults()
        {
            Mode = TrainTurnMode.AllTrainsAndTrams;
        }

        /// <summary>The game's IDs of the texts. A text without an entry here is a mistake in a language file.</summary>
        internal Dictionary<string, string> TextIds()
        {
            return new Dictionary<string, string>
            {
                { "Title", GetSettingsLocaleID() },
                { "Mode", GetOptionLabelLocaleID(nameof(Mode)) },
                { "ModeDescription", GetOptionDescLocaleID(nameof(Mode)) },
                { "ModeOff", GetEnumValueLocaleID(TrainTurnMode.Off) },
                { "ModeAllTrainsAndTrams", GetEnumValueLocaleID(TrainTurnMode.AllTrainsAndTrams) },
                { "ReloadExceptions", GetOptionLabelLocaleID(nameof(ReloadExceptions)) },
                { "ReloadExceptionsDescription", GetOptionDescLocaleID(nameof(ReloadExceptions)) },
                { "ExceptionsStatus", GetOptionLabelLocaleID(nameof(ExceptionsStatus)) },
                { "ExceptionsStatusDescription", GetOptionDescLocaleID(nameof(ExceptionsStatus)) },
                { "ExceptionsStatusValue", kStatusValueId },
            };
        }

        private static string StatusText()
        {
            // The active dictionary also holds the English texts that the language lacks.
            if (!GameManager.instance.localizationManager.activeDictionary.TryGetValue(kStatusValueId, out string format))
                format = "{0} + {1}";
            return format.Replace("{0}", TrainTypeExceptions.NeverTurnedCount.ToString(CultureInfo.InvariantCulture))
                .Replace("{1}", TrainTypeExceptions.AlwaysTurnedCount.ToString(CultureInfo.InvariantCulture));
        }
    }
}
