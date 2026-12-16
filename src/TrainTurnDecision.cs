namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>What the mod needs to know about a train to decide whether it should be turned.</summary>
    public struct TrainTurnFacts
    {
        public bool FirstIsEngine;
        public bool LastIsEngine;
        /// <summary>Its type is on the list of exceptions.</summary>
        public bool IsNeverTurned;
        public bool IsBoarding;
        public float Speed;
        public int BogiesAtPlatform;
        public int Bogies;
        public int LaneGaps;
    }

    /// <summary>Decides which trains are turned before they leave.</summary>
    public static class TrainTurnDecision
    {
        public const string Turn = "turn";

        // TrainNavigationSystem treats a train below this speed as standing.
        public const float StandingSpeed = 0.1f;

        /// <summary>First is the vehicle that leads in the direction of travel.</summary>
        public static string Decide(in TrainTurnFacts facts)
        {
            if (facts.FirstIsEngine)
                return facts.LastIsEngine ? "leave: engine at both ends" : "leave: engine already leads";
            if (!facts.LastIsEngine)
                return "leave: no engine at either end";
            if (facts.IsNeverTurned)
                return "leave: on the list of exceptions";
            if (facts.Speed >= StandingSpeed)
                return "skip: train is moving";
            if (facts.IsBoarding)
                return "skip: still boarding";
            if (facts.LaneGaps != 0)
                return "skip: lanes under the train are not connected";
            return Turn;
        }
    }
}