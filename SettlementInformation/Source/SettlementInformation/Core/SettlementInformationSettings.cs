using Verse;

namespace SettlementInformation.Core
{
    // Saved mod settings. Two switches: the labels under settlements, and the caravan list on the left edge.
    public class SettlementInformationSettings : ModSettings
    {
        public bool ShowSettlementLabels = true;
        public bool ShowCaravanList = true;
        // start value for new routes: false = carry on at each point, true = stop and wait (si-architecture 16)
        public bool NewRoutesStopAtPoints = false;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref ShowSettlementLabels, "showSettlementLabels", true);
            Scribe_Values.Look(ref ShowCaravanList, "showCaravanList", true);
            Scribe_Values.Look(ref NewRoutesStopAtPoints, "newRoutesStopAtPoints", false);
        }
    }
}
