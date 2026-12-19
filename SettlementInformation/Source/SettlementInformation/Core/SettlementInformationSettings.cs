using Verse;

namespace SettlementInformation.Core
{
    // Saved mod settings. Two switches: the labels under settlements, and the caravan list on the left edge.
    public class SettlementInformationSettings : ModSettings
    {
        public bool ShowSettlementLabels = true;
        public bool ShowCaravanList = true;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ShowSettlementLabels, "showSettlementLabels", true);
            Scribe_Values.Look(ref ShowCaravanList, "showCaravanList", true);
        }
    }
}
