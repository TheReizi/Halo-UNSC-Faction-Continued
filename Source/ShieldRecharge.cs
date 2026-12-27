using System.Collections.Generic;
using System.Xml;
using ModSettingsFramework;
using Verse;

namespace HaloUNSC
{
    // MSF 1.4 has no radio groups. Use one localized group on all versions.
    public sealed class ShieldRecharge : PatchOperationModSettings
    {
        public sealed class Option
        {
            public string id;
            public bool defaultValue;
            public List<PatchOperation> operations;
        }

        public List<Option> options;

        private Option Selected(ModSettingsContainer settings)
        {
            return options.Find(o => settings.PatchOperationEnabled(o.id, o.defaultValue))
                ?? options.Find(o => o.defaultValue);
        }

        public override void DoSettings(ModSettingsContainer container, Listing_Standard list)
        {
            float top = list.CurHeight;
            list.Label(id.Translate(), -1f, (id + "_Tip").Translate());
            var selected = Selected(container);
            foreach (var option in options)
            {
                if (!list.RadioButton(option.id.Translate(), selected == option, 0f, (option.id + "_Tip").Translate())) continue;
                foreach (var entry in options)
                    container.patchOperationStates[entry.id] = entry == option;
            }
            scrollHeight = list.CurHeight - top;
        }

        protected override bool ApplyWorker(XmlDocument xml)
        {
            if (!CanRun()) return true;
            foreach (var operation in Selected(SettingsContainer).operations)
                if (!operation.Apply(xml)) return false;
            return true;
        }
    }
}
