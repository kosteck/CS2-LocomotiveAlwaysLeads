using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Colossal.Serialization.Entities;
using Game;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Routes;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using CargoTransport = Game.Vehicles.CargoTransport;
using PublicTransport = Game.Vehicles.PublicTransport;
using TrackLane = Game.Net.TrackLane;
using Transform = Game.Objects.Transform;

namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>
    /// Runs right after the game's train AI and before trains move. Finds trains that are about to leave with the engine at the rear,
    /// because the AI just reversed them or because they stood like that, turns them. Every case goes to the log only at the level DEBUG.
    /// </summary>
    public sealed partial class TrainDepartureSystem : GameSystemBase
    {
        private const int kUpdatesPerSummary = 1024;
        private const uint kFramesUntilCheck = 1024;
        // Safety net: a train that the game reverses again and again must not be turned every time.
        private const uint kFramesBetweenTurns = 512;
        // A train that stops this close to the end of its route has arrived there, it is not waiting on the way.
        private const float kArrivalDistance = 5f;
        // In addition to its own length, a train may run backwards this far to a point where the game reverses it again.
        private const float kShortDistance = 200f;

        private struct TurnRecord
        {
            public uint Frame;
            public float3 Position;
            public bool Checked;
            /// <summary>Turned after a reversal by the game, not because it stood with the engine at the rear.</summary>
            public bool AfterReversal;
        }

        private TrainOrderSnapshotSystem m_SnapshotSystem;
        private SimulationSystem m_SimulationSystem;
        private EntityQuery m_TrainQuery;
        private TrainTurner m_Turner;

        private readonly Dictionary<Entity, TurnRecord> m_Turns = new Dictionary<Entity, TurnRecord>();
        /// <summary>Standing trains that could not be turned. Tried again only after they moved or were reversed.</summary>
        private readonly HashSet<Entity> m_RefusedWhileStanding = new HashSet<Entity>();
        private readonly Dictionary<Entity, uint> m_LastReversalFrame = new Dictionary<Entity, uint>();
        private readonly HashSet<Entity> m_LoggedLocomotivePrefabs = new HashSet<Entity>();
        /// <summary>Looked up once per prefab, because names are slow to get.</summary>
        private readonly Dictionary<Entity, bool> m_NeverTurnedPrefabs = new Dictionary<Entity, bool>();
        private readonly Dictionary<Entity, bool> m_AlwaysTurnedPrefabs = new Dictionary<Entity, bool>();
        private readonly HashSet<Entity> m_NotedPrefabs = new HashSet<Entity>();
        private int m_ExceptionsRevision;
        private readonly SortedDictionary<string, int> m_CaseCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        private readonly Stopwatch m_OwnTime = new Stopwatch();
        private int m_Updates;
        private double m_WorstMs;

        internal Func<TrainTurnMode> Mode = () => TrainTurnMode.AllTrainsAndTrams;
        internal Action<string> Write = message => LocomotiveAlwaysLeadsMod.Log.Info(message);
        /// <summary>Single cases, summaries and cost: only for someone who looks for a fault.</summary>
        internal Action<string> WriteDetail = message => LocomotiveAlwaysLeadsMod.Log.Debug(message);
        internal Action<Exception> WriteError = e => LocomotiveAlwaysLeadsMod.Log.Error(e, "Turning trains switched itself off after an error; trains run as without the mod until a city is loaded again");
        internal Func<bool> DetailsWanted = () => LocomotiveAlwaysLeadsMod.Log.isDebugEnabled;
        /// <summary>Replaces the game's prefab names in offline tests.</summary>
        internal Func<Entity, string> PrefabName = null;

        // Same rhythm as TransportTrainAISystem.
        public override int GetUpdateInterval(SystemUpdatePhase phase) => 16;
        public override int GetUpdateOffset(SystemUpdatePhase phase) => 3;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_SnapshotSystem = World.GetOrCreateSystemManaged<TrainOrderSnapshotSystem>();
            m_Turner = new TrainTurner(this);
            m_TrainQuery = GetEntityQuery(TrainOrderSnapshotSystem.MovingTransportTrains());
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            // After an error both systems stay off only for the city in which it happened.
            Enabled = true;
            m_SnapshotSystem.Enabled = true;
            // Entities of the previous city mean nothing in the next one.
            m_LastReversalFrame.Clear();
            m_Turns.Clear();
            m_RefusedWhileStanding.Clear();
            m_LoggedLocomotivePrefabs.Clear();
            m_NeverTurnedPrefabs.Clear();
            m_AlwaysTurnedPrefabs.Clear();
            m_NotedPrefabs.Clear();
            m_CaseCounts.Clear();
            m_SnapshotSystem.Snapshots.Clear();
            m_Updates = 0;
        }

        protected override void OnUpdate()
        {
            try
            {
                if (Mode() == TrainTurnMode.Off)
                    return;
                if (!DetailsWanted())
                {
                    ScanTrains(false);
                    return;
                }
                double before = m_OwnTime.Elapsed.TotalMilliseconds;
                m_OwnTime.Start();
                bool summary = ++m_Updates % kUpdatesPerSummary == 0;
                ScanTrains(summary);
                m_OwnTime.Stop();
                m_WorstMs = Math.Max(m_WorstMs, m_OwnTime.Elapsed.TotalMilliseconds - before);
                if (summary)
                    WriteCost();
            }
            catch (Exception e)
            {
                Enabled = false;
                m_SnapshotSystem.Enabled = false;
                WriteError(e);
            }
        }

        private void ScanTrains(bool summary)
        {
            if (m_ExceptionsRevision != TrainTypeExceptions.Revision)
            {
                m_ExceptionsRevision = TrainTypeExceptions.Revision;
                m_NeverTurnedPrefabs.Clear();
                m_AlwaysTurnedPrefabs.Clear();
                m_NotedPrefabs.Clear();
            }
            int trainCount = 0, engineLeads = 0, engineAtRear = 0, exceptions = 0;
            using (NativeArray<Entity> trains = m_TrainQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity train in trains)
                {
                    DynamicBuffer<LayoutElement> layout = EntityManager.GetBuffer<LayoutElement>(train, true);
                    if (layout.Length == 0)
                        continue;

                    Entity first = layout[0].m_Vehicle;
                    Entity last = layout[layout.Length - 1].m_Vehicle;
                    bool isAlwaysTurned = IsAlwaysTurned(IsEngine(first) ? first : last);
                    if (!isAlwaysTurned && (layout.Length == 1 || !IsTrainOrTram(first)))
                        continue;
                    ReadEnds(layout, out bool firstIsEngine, out bool lastIsEngine);
                    bool isException = firstIsEngine != lastIsEngine && IsNeverTurned(firstIsEngine ? first : last);
                    LogNewTrainType(IsEngine(first) ? first : last, layout);
                    if (isAlwaysTurned && firstIsEngine == lastIsEngine)
                        LogUselessEntry(firstIsEngine ? first : last, firstIsEngine);

                    if (m_SnapshotSystem.Snapshots.TryGetValue(train, out TrainOrderSnapshot snapshot)
                        && (snapshot.First != first || layout.Length == 1 && snapshot.FirstIsBackwards != IsBackwards(first)))
                        HandleReversal(train, layout, snapshot);
                    else if (!firstIsEngine && lastIsEngine && !isException)
                        HandleEngineAtRear(train, layout);
                    if (m_Turns.TryGetValue(train, out TurnRecord turn) && !turn.Checked && SimulationFrame() - turn.Frame >= kFramesUntilCheck)
                        LogAfterTurn(train, layout, turn);

                    if (!summary)
                        continue;
                    trainCount++;
                    if (isException)
                        exceptions++;
                    else if (firstIsEngine && !lastIsEngine)
                        engineLeads++;
                    else if (!firstIsEngine && lastIsEngine)
                        engineAtRear++;
                }
            }
            if (summary)
                WriteSummary(trainCount, engineLeads, engineAtRear, exceptions);
        }

        private void HandleReversal(Entity train, DynamicBuffer<LayoutElement> layout, TrainOrderSnapshot snapshot)
        {
            m_RefusedWhileStanding.Remove(train);
            // The game reverses a train either for a new path or when it reached a "return" point on the way.
            string cause = (snapshot.PathState & PathFlags.Updated) != 0 ? "new path"
                : (snapshot.FrontLaneFlags & TrainLaneFlags.Return) != 0 ? "return point"
                : "unknown";
            HandleTrain(train, layout, "REVERSED", cause, true);
            m_LastReversalFrame[train] = SimulationFrame();
        }

        /// <summary>No reversal now, but the engine is at the rear, for example in a city that was saved that way.</summary>
        private void HandleEngineAtRear(Entity train, DynamicBuffer<LayoutElement> layout)
        {
            if (EntityManager.GetComponentData<TrainNavigation>(layout[0].m_Vehicle).m_Speed >= TrainTurnDecision.StandingSpeed)
            {
                m_RefusedWhileStanding.Remove(train);
                return;
            }
            if (!m_RefusedWhileStanding.Contains(train) && !WasTurnedRecently(train) && IsReadyToLeave(train, layout[0].m_Vehicle))
                HandleTrain(train, layout, "STANDING", "engine was at the rear", false);
        }

        /// <summary>The train has a route ahead and nothing left to do where it stands.</summary>
        private bool IsReadyToLeave(Entity train, Entity first)
        {
            if (IsBoarding(train) || EntityManager.HasComponent<TripSource>(train) || EntityManager.HasComponent<OutOfControl>(train))
                return false;
            PathOwner path = EntityManager.GetComponentData<PathOwner>(train);
            if ((path.m_State & (PathFlags.Pending | PathFlags.Updated | PathFlags.Failed | PathFlags.Obsolete | PathFlags.DivertObsolete)) != 0)
                return false;
            // At the end of its route, or the game is about to reverse it.
            if ((EntityManager.GetComponentData<TrainCurrentLane>(first).m_Front.m_LaneFlags & (TrainLaneFlags.EndOfPath | TrainLaneFlags.Return)) != 0)
                return false;
            if (IsArriving(train, first) || ReversesSoon(train, EntityManager.GetBuffer<LayoutElement>(train, true), out _))
                return false;
            return EntityManager.GetBuffer<TrainNavigationLane>(train, true).Length != 0
                || path.m_ElementIndex < EntityManager.GetBuffer<PathElement>(train, true).Length;
        }

        /// <summary>
        /// The train is slower than <see cref="TrainTurnDecision.StandingSpeed"/> a moment before it has arrived at the end of its route.
        /// </summary>
        private bool IsArriving(Entity train, Entity first)
        {
            float distance = DistanceToFrontLaneExit(first);
            DynamicBuffer<TrainNavigationLane> ahead = EntityManager.GetBuffer<TrainNavigationLane>(train, true);
            for (int i = 0; i < ahead.Length && distance < kArrivalDistance; i++)
            {
                distance += LaneDistance(ahead[i].m_Lane, ahead[i].m_CurvePosition.x, ahead[i].m_CurvePosition.y);
                if ((ahead[i].m_Flags & TrainLaneFlags.EndOfPath) != 0)
                    return distance < kArrivalDistance;
            }
            return false;
        }

        /// <summary>
        /// The route leads to a return point after a short distance. The game reverses the train there anyway, so it may run
        /// backwards until then instead of changing ends again and again.
        /// </summary>
        private bool ReversesSoon(Entity train, DynamicBuffer<LayoutElement> layout, out float distance)
        {
            // Up to a return point a train runs at least its own length, to clear the switch behind it.
            float limit = kShortDistance + LengthOf(layout);
            distance = DistanceToFrontLaneExit(layout[0].m_Vehicle);
            DynamicBuffer<TrainNavigationLane> ahead = EntityManager.GetBuffer<TrainNavigationLane>(train, true);
            for (int i = 0; i < ahead.Length && distance < limit; i++)
            {
                distance += LaneDistance(ahead[i].m_Lane, ahead[i].m_CurvePosition.x, ahead[i].m_CurvePosition.y);
                if ((ahead[i].m_Flags & TrainLaneFlags.Return) != 0)
                    return distance < limit;
            }
            DynamicBuffer<PathElement> path = EntityManager.GetBuffer<PathElement>(train, true);
            for (int i = EntityManager.GetComponentData<PathOwner>(train).m_ElementIndex; i < path.Length && distance < limit; i++)
            {
                distance += LaneDistance(path[i].m_Target, path[i].m_TargetDelta.x, path[i].m_TargetDelta.y);
                if ((path[i].m_Flags & PathElementFlags.Return) != 0)
                    return distance < limit;
            }
            return false;
        }

        private float LengthOf(DynamicBuffer<LayoutElement> layout)
        {
            float length = 0f;
            for (int i = 0; i < layout.Length; i++)
                length += math.csum(EntityManager.GetComponentData<TrainData>(EntityManager.GetComponentData<PrefabRef>(layout[i].m_Vehicle).m_Prefab).m_AttachOffsets);
            return length;
        }

        private float DistanceToFrontLaneExit(Entity first)
        {
            TrainBogieLane front = EntityManager.GetComponentData<TrainCurrentLane>(first).m_Front;
            return LaneDistance(front.m_Lane, front.m_CurvePosition.y, front.m_CurvePosition.w);
        }

        private float LaneDistance(Entity lane, float from, float to)
        {
            return EntityManager.HasComponent<Curve>(lane) ? EntityManager.GetComponentData<Curve>(lane).m_Length * math.abs(to - from) : 0f;
        }

        private bool IsBoarding(Entity train)
        {
            return EntityManager.HasComponent<PublicTransport>(train) && (EntityManager.GetComponentData<PublicTransport>(train).m_State & PublicTransportFlags.Boarding) != 0
                || EntityManager.HasComponent<CargoTransport>(train) && (EntityManager.GetComponentData<CargoTransport>(train).m_State & CargoTransportFlags.Boarding) != 0;
        }

        private bool WasTurnedRecently(Entity train)
        {
            return m_Turns.TryGetValue(train, out TurnRecord turn) && SimulationFrame() - turn.Frame < kFramesBetweenTurns;
        }

        private void HandleTrain(Entity train, DynamicBuffer<LayoutElement> layout, string kind, string cause, bool afterReversal)
        {
            Entity first = layout[0].m_Vehicle;
            Entity last = layout[layout.Length - 1].m_Vehicle;
            PublicTransportFlags passengerState = EntityManager.HasComponent<PublicTransport>(train) ? EntityManager.GetComponentData<PublicTransport>(train).m_State : 0;
            CargoTransportFlags cargoState = EntityManager.HasComponent<CargoTransport>(train) ? EntityManager.GetComponentData<CargoTransport>(train).m_State : 0;

            ReadEnds(layout, out bool firstIsEngine, out bool lastIsEngine);
            var facts = new TrainTurnFacts
            {
                FirstIsEngine = firstIsEngine,
                LastIsEngine = lastIsEngine,
                IsNeverTurned = firstIsEngine != lastIsEngine && IsNeverTurned(firstIsEngine ? first : last),
                IsBoarding = IsBoarding(train),
                Speed = EntityManager.GetComponentData<TrainNavigation>(first).m_Speed,
            };
            ReadLanes(layout, ref facts);
            uint frame = SimulationFrame();
            string decision = TrainTurnDecision.Decide(facts);
            string summaryDecision = null;
            if (decision == TrainTurnDecision.Turn)
            {
                // A turn while standing does not count: the game may reverse the train right after it, and then the engine is at the rear again.
                bool turnedRecently = WasTurnedRecently(train) && m_Turns[train].AfterReversal;
                bool reversesSoon = ReversesSoon(train, layout, out float distance);
                // Without the distance, or the summary would get a line for every distance.
                summaryDecision = reversesSoon ? "not turned: the game reverses it again soon" : null;
                decision = reversesSoon ? "not turned: the game reverses it again in " + distance.ToString("F0", CultureInfo.InvariantCulture) + " m"
                    : turnedRecently ? "not turned: turned a moment ago" : m_Turner.TryTurn(train);
                if (decision == TrainTurner.Turned)
                {
                    first = layout[0].m_Vehicle;
                    m_Turns[train] = new TurnRecord { Frame = frame, Position = EntityManager.GetComponentData<Transform>(first).m_Position, AfterReversal = afterReversal };
                }
                else if (!turnedRecently && !reversesSoon)
                {
                    m_RefusedWhileStanding.Add(train);
                }
            }
            else if (facts.LaneGaps != 0)
            {
                m_RefusedWhileStanding.Add(train);
            }

            if (!DetailsWanted())
                return;

            string place = facts.BogiesAtPlatform != 0 ? "platform" : "elsewhere";

            string sincePrevious = m_LastReversalFrame.TryGetValue(train, out uint previous) ? (frame - previous) + " frames ago" : "none";
            CountPassengers(layout, out int passengers, out int notReady, out int exiting);

            float3 position = EntityManager.GetComponentData<Transform>(first).m_Position;
            WriteDetail(string.Format(CultureInfo.InvariantCulture,
                "{18} | {0} | cause: {1} | place: {2}, {3}/{4} bogies on platform track, x={5:F0} z={6:F0} | speed {7:F2} | state: {8} | passengers {9}, not ready {10}, exiting {11} | lane gaps {12} | line {13} | {19} {14} | previous reversal: {15} | frame {16} | now leading to rear: {17}",
                decision, cause, place, facts.BogiesAtPlatform, facts.Bogies, position.x, position.z, facts.Speed,
                EntityManager.HasComponent<CargoTransport>(train) ? "cargo, " + cargoState : "passenger, " + passengerState,
                passengers, notReady, exiting, facts.LaneGaps, LineNumber(train), train.Index + ":" + train.Version, sincePrevious, frame, Consist(layout), kind,
                KindOf(first)));

            string key = kind + " | " + (summaryDecision ?? decision) + " | " + cause + " | " + place;
            m_CaseCounts.TryGetValue(key, out int count);
            m_CaseCounts[key] = count + 1;
        }

        /// <summary>One line some time after a turn: did the train drive away, with the engine in front and all vehicles together?</summary>
        private void LogAfterTurn(Entity train, DynamicBuffer<LayoutElement> layout, TurnRecord turn)
        {
            turn.Checked = true;
            m_Turns[train] = turn;
            if (!DetailsWanted())
                return;

            Entity first = layout[0].m_Vehicle;
            Entity last = layout[layout.Length - 1].m_Vehicle;
            ReadEnds(layout, out bool engineLeads, out _);
            float3 position = EntityManager.GetComponentData<Transform>(first).m_Position;
            WriteDetail(string.Format(CultureInfo.InvariantCulture,
                "AFTER TURN | train {0} | {1} frames later | engine leads: {2} | moved {3:F0} m | speed {4:F2} | first to last vehicle {5:F0} m | path state: {6}",
                train.Index + ":" + train.Version, SimulationFrame() - turn.Frame, engineLeads ? "yes" : "no", math.distance(position, turn.Position),
                EntityManager.GetComponentData<TrainNavigation>(first).m_Speed,
                math.distance(position, EntityManager.GetComponentData<Transform>(last).m_Position), EntityManager.GetComponentData<PathOwner>(train).m_State));
        }

        /// <summary>
        /// Counts bogies on platform track, and places where two neighbouring lanes under the train do not touch.
        /// Turning needs an unbroken list of lanes.
        /// </summary>
        private void ReadLanes(DynamicBuffer<LayoutElement> layout, ref TrainTurnFacts facts)
        {
            Entity previous = Entity.Null;
            for (int i = 0; i < layout.Length; i++)
            {
                TrainCurrentLane lane = EntityManager.GetComponentData<TrainCurrentLane>(layout[i].m_Vehicle);
                facts.Bogies += 2;
                facts.BogiesAtPlatform += (IsPlatform(lane.m_Front.m_Lane) ? 1 : 0) + (IsPlatform(lane.m_Rear.m_Lane) ? 1 : 0);
                // Front to rear: the front cache lies between the two bogies, the rear cache between this vehicle and the next.
                AddLane(lane.m_Front.m_Lane, ref previous, ref facts.LaneGaps);
                AddLane(lane.m_FrontCache.m_Lane, ref previous, ref facts.LaneGaps);
                AddLane(lane.m_Rear.m_Lane, ref previous, ref facts.LaneGaps);
                if (i != layout.Length - 1)
                    AddLane(lane.m_RearCache.m_Lane, ref previous, ref facts.LaneGaps);
            }
        }

        private void AddLane(Entity lane, ref Entity previous, ref int gaps)
        {
            if (lane == previous)
                return;
            if (previous != Entity.Null && !AreConnected(previous, lane))
                gaps++;
            previous = lane;
        }

        private bool AreConnected(Entity a, Entity b)
        {
            if (!EntityManager.HasComponent<Lane>(a) || !EntityManager.HasComponent<Lane>(b))
                return false;
            Lane laneA = EntityManager.GetComponentData<Lane>(a), laneB = EntityManager.GetComponentData<Lane>(b);
            return laneA.m_StartNode.Equals(laneB.m_StartNode) || laneA.m_StartNode.Equals(laneB.m_EndNode)
                || laneA.m_EndNode.Equals(laneB.m_StartNode) || laneA.m_EndNode.Equals(laneB.m_EndNode);
        }

        private bool IsPlatform(Entity lane)
        {
            return EntityManager.HasComponent<TrackLane>(lane)
                && (EntityManager.GetComponentData<TrackLane>(lane).m_Flags & TrackLaneFlags.Station) != 0;
        }

        private void CountPassengers(DynamicBuffer<LayoutElement> layout, out int all, out int notReady, out int exiting)
        {
            all = notReady = exiting = 0;
            for (int i = 0; i < layout.Length; i++)
            {
                if (!EntityManager.HasBuffer<Passenger>(layout[i].m_Vehicle))
                    continue;
                DynamicBuffer<Passenger> passengers = EntityManager.GetBuffer<Passenger>(layout[i].m_Vehicle, true);
                all += passengers.Length;
                for (int j = 0; j < passengers.Length; j++)
                {
                    Entity passenger = passengers[j].m_Passenger;
                    if (!EntityManager.HasComponent<CurrentVehicle>(passenger))
                        continue;
                    CreatureVehicleFlags flags = EntityManager.GetComponentData<CurrentVehicle>(passenger).m_Flags;
                    if ((flags & CreatureVehicleFlags.Ready) == 0)
                        notReady++;
                    if ((flags & CreatureVehicleFlags.Exiting) != 0)
                        exiting++;
                }
            }
        }

        /// <summary>The first time a kind of locomotive is seen, log its exact name and whether the game sees it as an engine.</summary>
        private void LogNewTrainType(Entity end, DynamicBuffer<LayoutElement> layout)
        {
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(end).m_Prefab;
            if (!m_LoggedLocomotivePrefabs.Add(prefab))
                return;
            string capacity = EntityManager.HasComponent<PublicTransportVehicleData>(prefab)
                ? EntityManager.GetComponentData<PublicTransportVehicleData>(prefab).m_PassengerCapacity.ToString(CultureInfo.InvariantCulture)
                : "none";
            Write("TRAIN TYPE | " + NameOf(end) + " | " + KindOf(end) + " | engine: " + (IsEngine(end) ? "yes" : "no") + " | own passenger capacity: " + capacity
                + " | leading to rear: " + Consist(layout));
        }

        private void LogUselessEntry(Entity end, bool engines)
        {
            if (m_NotedPrefabs.Add(EntityManager.GetComponentData<PrefabRef>(end).m_Prefab))
                Write("EXCEPTIONS | the entry in \"alwaysTurn\" changes nothing, " + (engines ? "engine at both ends" : "no engine at either end") + " | " + NameOf(end));
        }

        private string Consist(DynamicBuffer<LayoutElement> layout)
        {
            var text = new StringBuilder();
            for (int i = 0; i < layout.Length;)
            {
                string vehicle = Describe(layout[i].m_Vehicle);
                int count = 1;
                while (i + count < layout.Length && Describe(layout[i + count].m_Vehicle) == vehicle)
                    count++;
                if (i != 0)
                    text.Append(" + ");
                if (count != 1)
                    text.Append(count).Append("x ");
                text.Append(vehicle);
                i += count;
            }
            return text.ToString();
        }

        private string Describe(Entity vehicle)
        {
            return (IsEngine(vehicle) ? "[ENGINE] " : "") + NameOf(vehicle) + (IsBackwards(vehicle) ? " (backwards)" : "");
        }

        private void WriteSummary(int trains, int engineLeads, int engineAtRear, int exceptions)
        {
            var text = new StringBuilder();
            text.Append("SUMMARY | trains on the move ").Append(trains)
                .Append(", single-ended: engine leads ").Append(engineLeads)
                .Append(", engine at the rear ").Append(engineAtRear)
                .Append(", on the list of exceptions ").Append(exceptions)
                .Append(" | cases since loading:");
            if (m_CaseCounts.Count == 0)
                text.Append(" none");
            foreach (KeyValuePair<string, int> pair in m_CaseCounts)
                text.Append("\n    ").Append(pair.Value).Append("x ").Append(pair.Key);
            WriteDetail(text.ToString());
        }

        private void WriteCost()
        {
            WriteDetail(string.Format(CultureInfo.InvariantCulture, "COST | departure system per update (every 16 frames): average {0:F3} ms, worst {1:F1} ms",
                m_OwnTime.Elapsed.TotalMilliseconds / kUpdatesPerSummary, m_WorstMs));
            m_OwnTime.Reset();
            m_WorstMs = 0;
        }

        /// <summary>Metro uses the same components, but is left alone.</summary>
        private bool IsTrainOrTram(Entity vehicle)
        {
            TrackTypes type = TrackTypeOf(vehicle);
            return type == TrackTypes.Train || type == TrackTypes.Tram;
        }

        private string KindOf(Entity vehicle)
        {
            TrackTypes type = TrackTypeOf(vehicle);
            return type == TrackTypes.Tram ? "tram" : type == TrackTypes.Subway ? "metro" : "train";
        }

        private TrackTypes TrackTypeOf(Entity vehicle)
        {
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(vehicle).m_Prefab;
            return EntityManager.HasComponent<TrainData>(prefab) ? EntityManager.GetComponentData<TrainData>(prefab).m_TrackType : TrackTypes.None;
        }

        /// <summary>Is there an engine at the leading end and at the rear end? A single car counts as an engine at its own front.</summary>
        private void ReadEnds(DynamicBuffer<LayoutElement> layout, out bool firstIsEngine, out bool lastIsEngine)
        {
            Entity first = layout[0].m_Vehicle;
            firstIsEngine = IsEngine(first);
            lastIsEngine = IsEngine(layout[layout.Length - 1].m_Vehicle);
            if (layout.Length == 1 && firstIsEngine)
            {
                firstIsEngine = !IsBackwards(first);
                lastIsEngine = !firstIsEngine;
            }
        }

        private bool IsBackwards(Entity vehicle)
        {
            return (EntityManager.GetComponentData<Train>(vehicle).m_Flags & Game.Vehicles.TrainFlags.Reversed) != 0;
        }

        private bool IsNeverTurned(Entity engine) => LookUp(m_NeverTurnedPrefabs, engine, TrainTypeExceptions.IsNeverTurned);

        private bool IsAlwaysTurned(Entity engine) => LookUp(m_AlwaysTurnedPrefabs, engine, TrainTypeExceptions.IsAlwaysTurned);

        private bool LookUp(Dictionary<Entity, bool> known, Entity vehicle, Func<string, bool> rule)
        {
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(vehicle).m_Prefab;
            if (!known.TryGetValue(prefab, out bool result))
                known[prefab] = result = rule(NameOf(vehicle));
            return result;
        }

        private bool IsEngine(Entity vehicle)
        {
            return EntityManager.HasComponent<TrainEngineData>(EntityManager.GetComponentData<PrefabRef>(vehicle).m_Prefab);
        }

        private string LineNumber(Entity train)
        {
            if (!EntityManager.HasComponent<CurrentRoute>(train))
                return "none";
            Entity route = EntityManager.GetComponentData<CurrentRoute>(train).m_Route;
            return EntityManager.HasComponent<RouteNumber>(route)
                ? EntityManager.GetComponentData<RouteNumber>(route).m_Number.ToString(CultureInfo.InvariantCulture)
                : "unknown";
        }

        private uint SimulationFrame()
        {
            if (m_SimulationSystem == null)
                m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            return m_SimulationSystem.frameIndex;
        }

        private string NameOf(Entity vehicle)
        {
            Entity prefab = EntityManager.GetComponentData<PrefabRef>(vehicle).m_Prefab;
            if (PrefabName != null)
                return PrefabName(prefab);
            PrefabSystem prefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            return prefabSystem.TryGetPrefab(prefab, out PrefabBase prefabBase) ? prefabBase.name : "unknown prefab " + prefab.Index;
        }
    }
}