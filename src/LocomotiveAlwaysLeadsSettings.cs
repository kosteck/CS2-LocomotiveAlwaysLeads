using System;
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
        private const string kSwitchedOffId = nameof(CS2LocomotiveAlwaysLeads) + ".SwitchedOff";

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

        [SettingsUIButton]
        public bool OpenPlayerExceptionsFolder
        {
            set { m_Mod?.OpenPlayerExceptionsFolder(); }
        }

        /// <summary>Shown as text: the size of the list, why the file could not be read, or that the mod switched itself off.</summary>
        public string ExceptionsStatus => IsSwitchedOff() ? "! " + Text(kSwitchedOffId, "switched off after an error")
            : ExceptionsError != null ? "! " + ExceptionsError
            : StatusText(TrainTypeExceptions.Mod);

        /// <summary>Shown as text: the size of the player's own list, or why the file could not be read.</summary>
        public string PlayerExceptionsStatus => PlayerExceptionsError != null ? "! " + PlayerExceptionsError : StatusText(TrainTypeExceptions.Player);

        internal string ExceptionsError;
        internal string PlayerExceptionsError;
        /// <summary>The mod stopped turning trains after an error.</summary>
        internal Func<bool> IsSwitchedOff = () => false;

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
                { "OpenPlayerExceptionsFolder", GetOptionLabelLocaleID(nameof(OpenPlayerExceptionsFolder)) },
                { "OpenPlayerExceptionsFolderDescription", GetOptionDescLocaleID(nameof(OpenPlayerExceptionsFolder)) },
                { "PlayerExceptionsStatus", GetOptionLabelLocaleID(nameof(PlayerExceptionsStatus)) },
                { "PlayerExceptionsStatusDescription", GetOptionDescLocaleID(nameof(PlayerExceptionsStatus)) },
                { "ExceptionsStatusValue", kStatusValueId },
                { "SwitchedOff", kSwitchedOffId },
            };
        }

        private static string StatusText(TrainTypeExceptionList list)
        {
            return Text(kStatusValueId, "{0} + {1}").Replace("{0}", list.NeverTurnedCount.ToString(CultureInfo.InvariantCulture))
                .Replace("{1}", list.AlwaysTurnedCount.ToString(CultureInfo.InvariantCulture));
        }

        private static string Text(string id, string fallback)
        {
            // The active dictionary also holds the English texts that the language lacks.
            return GameManager.instance.localizationManager.activeDictionary.TryGetValue(id, out string text) ? text : fallback;
        }
    }
}
