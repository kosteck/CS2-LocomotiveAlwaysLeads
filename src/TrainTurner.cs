using System;
using System.Collections.Generic;
using System.Globalization;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using ConnectionLane = Game.Net.ConnectionLane;
using TrackLane = Game.Net.TrackLane;
using TrainFlags = Game.Vehicles.TrainFlags;
using Transform = Game.Objects.Transform;

namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>
    /// Mirrors a standing train in place before it leaves with its engine at the rear: same stretch of track, same direction of travel,
    /// original vehicle order. Follows what the game does when it spawns a train.
    /// If the train does not fit, or placing it fails, the vehicles are put back as they were. The steps after that (route, pantographs,
    /// lane objects, drawn positions) are not undone if one of them throws; <see cref="TrainDepartureSystem"/> then switches itself off.
    /// </summary>
    public sealed class TrainTurner
    {
        public const string Turned = "TURNED";

        /// <summary>A lane under the train. The ends are curve positions, seen in the direction of travel.</summary>
        private struct LaneSpan
        {
            public Entity Lane;
            public float RearEnd;
            public float FrontEnd;
        }

        private struct VehicleBackup
        {
            public Entity Vehicle;
            public Train Train;
            public TrainCurrentLane Lane;
            public TrainNavigation Navigation;
            public Transform Transform;
        }

        // Shorter than this and the last vehicles would be pushed together.
        private const float kCouplingTolerance = 0.25f;
        // Lanes that follow each other touch. More than a few metres means that the route belongs somewhere else.
        private const float kLargestPathGap = 15f;

        private readonly SystemBase m_System;
        private readonly List<LaneSpan> m_Lanes = new List<LaneSpan>();
        private readonly List<VehicleBackup> m_Backup = new List<VehicleBackup>();

        private EntityManager EntityManager => m_System.EntityManager;

        public TrainTurner(SystemBase system)
        {
            m_System = system;
        }

        /// <summary>Returns <see cref="Turned"/>, or the reason why the train was left as it was.</summary>
        public string TryTurn(Entity train)
        {
            CompleteJobs();
            DynamicBuffer<LayoutElement> layout = EntityManager.GetBuffer<LayoutElement>(train);
            string problem = CollectLanes(layout);
            if (problem != null)
                return "not turned: " + problem;

            // The path was made for the end that leads now. It goes on from the lane under that end,
            // or from the next lane, for example behind a switch where the game reversed the train on its way.
            DynamicBuffer<TrainNavigationLane> navigationLanes = EntityManager.GetBuffer<TrainNavigationLane>(train);
            DynamicBuffer<PathElement> path = EntityManager.GetBuffer<PathElement>(train);
            int pathIndex = EntityManager.GetComponentData<PathOwner>(train).m_ElementIndex;
            Entity nextLane;
            float2 nextDelta;
            if (navigationLanes.Length != 0)
            {
                nextLane = navigationLanes[0].m_Lane;
                nextDelta = navigationLanes[0].m_CurvePosition;
            }
            else if (pathIndex < path.Length)
            {
                nextLane = path[pathIndex].m_Target;
                nextDelta = path[pathIndex].m_TargetDelta;
            }
            else
            {
                return "not turned: no path";
            }
            LaneSpan first = m_Lanes[0];
            float forward = math.sign(first.FrontEnd - first.RearEnd);
            bool sameLane = nextLane == first.Lane;
            // Where the game wants the leading bogie to leave its lane.
            float laneExit = EntityManager.GetComponentData<TrainCurrentLane>(layout[0].m_Vehicle).m_Front.m_CurvePosition.w;
            if (sameLane)
            {
                if ((nextDelta.y - nextDelta.x) * forward < 0f)
                    return "not turned: the path starts in the other direction";
            }
            else
            {
                if (m_Lanes.Exists(span => span.Lane == nextLane))
                    return "not turned: the path goes back under the train";
                if (!EntityManager.HasComponent<Curve>(nextLane))
                    return "not turned: the path goes on without a lane";
                float gap = math.distance(PositionOn(first.Lane, laneExit), PositionOn(nextLane, nextDelta.x));
                if (gap > kLargestPathGap)
                    return "not turned: the path goes on " + gap.ToString("F0", CultureInfo.InvariantCulture) + " m away";
            }

            float nose = NosePosition(layout[0].m_Vehicle, first, forward, sameLane ? nextDelta.y : first.FrontEnd);

            Backup(layout);
            try
            {
                Place(train, layout, nose);
                if (!IsCoupled(layout))
                {
                    Restore(layout);
                    return "not turned: not enough track at the rear";
                }
                if (!FillLaneCaches(layout))
                {
                    Restore(layout);
                    return "not turned: too many short lanes between two bogies";
                }
            }
            catch
            {
                Restore(layout);
                throw;
            }

            // The new leading bogie may stand further back than the old one.
            Entity leadLane = EntityManager.GetComponentData<TrainCurrentLane>(layout[0].m_Vehicle).m_Front.m_Lane;
            int leadIndex = m_Lanes.FindIndex(span => span.Lane == leadLane);
            if (sameLane)
            {
                nextDelta.x = leadIndex == 0 ? nose : first.RearEnd;
                if (navigationLanes.Length != 0)
                {
                    TrainNavigationLane lane = navigationLanes[0];
                    lane.m_CurvePosition = nextDelta;
                    navigationLanes[0] = lane;
                }
                else
                {
                    PathElement element = path[pathIndex];
                    element.m_TargetDelta = nextDelta;
                    path[pathIndex] = element;
                }
            }
            else if (leadIndex == 0)
            {
                SetLaneExit(layout, first.Lane, forward, laneExit);
            }
            else
            {
                InsertLane(navigationLanes, first.Lane, new float2(first.RearEnd, laneExit));
            }
            for (int i = 1; i < leadIndex; i++)
                InsertLane(navigationLanes, m_Lanes[i].Lane, new float2(m_Lanes[i].RearEnd, m_Lanes[i].FrontEnd));

            UpdatePantographs(layout);
            UpdateLaneObjects();
            UpdateFrames(layout);
            return Turned;
        }

        /// <summary>Puts a lane that the train already occupies in front of its route.</summary>
        private static void InsertLane(DynamicBuffer<TrainNavigationLane> navigationLanes, Entity lane, float2 curvePosition)
        {
            navigationLanes.Insert(0, new TrainNavigationLane { m_Lane = lane, m_CurvePosition = curvePosition, m_Flags = TrainLaneFlags.Reserved });
        }

        /// <summary>Lets every bogie on the first lane run to the point where the route leaves it.</summary>
        private void SetLaneExit(DynamicBuffer<LayoutElement> layout, Entity lane, float forward, float exit)
        {
            float lead = EntityManager.GetComponentData<TrainCurrentLane>(layout[0].m_Vehicle).m_Front.m_CurvePosition.y;
            // A train never runs back.
            if ((exit - lead) * forward < 0f)
                exit = lead;
            for (int i = 0; i < layout.Length; i++)
            {
                TrainCurrentLane current = EntityManager.GetComponentData<TrainCurrentLane>(layout[i].m_Vehicle);
                if (current.m_Front.m_Lane == lane)
                    current.m_Front.m_CurvePosition.w = exit;
                if (current.m_Rear.m_Lane == lane)
                    current.m_Rear.m_CurvePosition.w = exit;
                if (current.m_FrontCache.m_Lane == lane)
                    current.m_FrontCache.m_CurvePosition.y = exit;
                if (current.m_RearCache.m_Lane == lane)
                    current.m_RearCache.m_CurvePosition.y = exit;
                EntityManager.SetComponentData(layout[i].m_Vehicle, current);
            }
        }

        private float3 PositionOn(Entity lane, float curvePosition)
        {
            return MathUtils.Position(EntityManager.GetComponentData<Curve>(lane).m_Bezier, curvePosition);
        }

        /// <summary>Everything below works on the main thread, so no job may still use these components.</summary>
        private void CompleteJobs()
        {
            EntityManager.CompleteDependencyBeforeRW<LayoutElement>();
            EntityManager.CompleteDependencyBeforeRW<Train>();
            EntityManager.CompleteDependencyBeforeRW<TrainCurrentLane>();
            EntityManager.CompleteDependencyBeforeRW<TrainNavigation>();
            EntityManager.CompleteDependencyBeforeRW<TrainNavigationLane>();
            EntityManager.CompleteDependencyBeforeRW<PathElement>();
            EntityManager.CompleteDependencyBeforeRW<Transform>();
            EntityManager.CompleteDependencyBeforeRW<Moving>();
            EntityManager.CompleteDependencyBeforeRW<TransformFrame>();
            EntityManager.CompleteDependencyBeforeRW<TrainBogieFrame>();
            EntityManager.CompleteDependencyBeforeRW<ParkedTrain>();
            EntityManager.CompleteDependencyBeforeRW<LaneObject>();
            EntityManager.CompleteDependencyBeforeRO<Curve>();
            EntityManager.CompleteDependencyBeforeRO<Lane>();
            EntityManager.CompleteDependencyBeforeRO<ConnectionLane>();
            EntityManager.CompleteDependencyBeforeRO<PrefabRef>();
            EntityManager.CompleteDependencyBeforeRO<TrainData>();
        }

        /// <summary>Fills m_Lanes with the lanes under the train, front to rear. Returns a problem or null.</summary>
        private string CollectLanes(DynamicBuffer<LayoutElement> layout)
        {
            m_Lanes.Clear();
            for (int i = 0; i < layout.Length; i++)
            {
                TrainCurrentLane lane = EntityManager.GetComponentData<TrainCurrentLane>(layout[i].m_Vehicle);
                AddLane(lane.m_Front.m_Lane);
                AddLane(lane.m_FrontCache.m_Lane);
                AddLane(lane.m_Rear.m_Lane);
                if (i != layout.Length - 1)
                    AddLane(lane.m_RearCache.m_Lane);
            }
            foreach (LaneSpan span in m_Lanes)
            {
                if (!EntityManager.HasComponent<TrackLane>(span.Lane) || !EntityManager.HasComponent<Curve>(span.Lane) || !EntityManager.HasComponent<Lane>(span.Lane))
                    return "a lane under the train is not normal track";
            }

            if (m_Lanes.Count == 1)
            {
                float front = EntityManager.GetComponentData<TrainCurrentLane>(layout[0].m_Vehicle).m_Front.m_CurvePosition.y;
                float rear = EntityManager.GetComponentData<TrainCurrentLane>(layout[layout.Length - 1].m_Vehicle).m_Rear.m_CurvePosition.y;
                if (front == rear)
                    return "direction on the lane is unclear";
                m_Lanes[0] = Span(m_Lanes[0].Lane, front > rear ? 0f : 1f);
                return null;
            }
            for (int i = 0; i < m_Lanes.Count; i++)
            {
                if (i == m_Lanes.Count - 1)
                {
                    if (!TryFindSharedEnd(m_Lanes[i].Lane, m_Lanes[i - 1].Lane, out float frontEnd))
                        return "lanes are not connected";
                    m_Lanes[i] = Span(m_Lanes[i].Lane, 1f - frontEnd);
                }
                else
                {
                    if (!TryFindSharedEnd(m_Lanes[i].Lane, m_Lanes[i + 1].Lane, out float rearEnd))
                        return "lanes are not connected";
                    if (i != 0 && (!TryFindSharedEnd(m_Lanes[i].Lane, m_Lanes[i - 1].Lane, out float frontEnd) || frontEnd == rearEnd))
                        return "lanes double back";
                    m_Lanes[i] = Span(m_Lanes[i].Lane, rearEnd);
                }
            }
            return null;
        }

        private void AddLane(Entity lane)
        {
            // A cache may still hold a lane that both bogies have left; drop such a detour.
            int known = m_Lanes.FindIndex(span => span.Lane == lane);
            if (known < 0)
                m_Lanes.Add(new LaneSpan { Lane = lane });
            else
                m_Lanes.RemoveRange(known + 1, m_Lanes.Count - known - 1);
        }

        private static LaneSpan Span(Entity lane, float rearEnd)
        {
            return new LaneSpan { Lane = lane, RearEnd = rearEnd, FrontEnd = 1f - rearEnd };
        }

        /// <summary>Which end of the lane (0 or 1) touches the neighbour.</summary>
        private bool TryFindSharedEnd(Entity lane, Entity neighbour, out float end)
        {
            Lane a = EntityManager.GetComponentData<Lane>(lane), b = EntityManager.GetComponentData<Lane>(neighbour);
            end = a.m_EndNode.Equals(b.m_StartNode) || a.m_EndNode.Equals(b.m_EndNode) ? 1f : 0f;
            return end == 1f || a.m_StartNode.Equals(b.m_StartNode) || a.m_StartNode.Equals(b.m_EndNode);
        }

        /// <summary>Curve position of the train's front coupling, at most the point where the path leaves the first lane.</summary>
        private float NosePosition(Entity firstVehicle, LaneSpan lane, float forward, float limit)
        {
            TrainData data = DirectedTrainData(firstVehicle);
            float overhang = math.max(0f, data.m_AttachOffsets.x - data.m_BogieOffsets.x);
            float length = math.max(0.1f, EntityManager.GetComponentData<Curve>(lane.Lane).m_Length);
            float bogie = EntityManager.GetComponentData<TrainCurrentLane>(firstVehicle).m_Front.m_CurvePosition.y;
            float nose = bogie + forward * overhang / length;
            return forward > 0f ? math.min(nose, limit) : math.max(nose, limit);
        }

        /// <summary>Offsets with x towards the front of the train.</summary>
        private TrainData DirectedTrainData(Entity vehicle)
        {
            TrainData data = EntityManager.GetComponentData<TrainData>(EntityManager.GetComponentData<PrefabRef>(vehicle).m_Prefab);
            if ((EntityManager.GetComponentData<Train>(vehicle).m_Flags & TrainFlags.Reversed) != 0)
            {
                data.m_BogieOffsets = data.m_BogieOffsets.yx;
                data.m_AttachOffsets = data.m_AttachOffsets.yx;
            }
            return data;
        }

        private void Backup(DynamicBuffer<LayoutElement> layout)
        {
            m_Backup.Clear();
            for (int i = 0; i < layout.Length; i++)
            {
                Entity vehicle = layout[i].m_Vehicle;
                m_Backup.Add(new VehicleBackup
                {
                    Vehicle = vehicle,
                    Train = EntityManager.GetComponentData<Train>(vehicle),
                    Lane = EntityManager.GetComponentData<TrainCurrentLane>(vehicle),
                    Navigation = EntityManager.GetComponentData<TrainNavigation>(vehicle),
                    Transform = EntityManager.GetComponentData<Transform>(vehicle),
                });
            }
        }

        private void Restore(DynamicBuffer<LayoutElement> layout)
        {
            for (int i = 0; i < m_Backup.Count; i++)
            {
                VehicleBackup backup = m_Backup[i];
                layout[i] = new LayoutElement(backup.Vehicle);
                EntityManager.SetComponentData(backup.Vehicle, backup.Train);
                EntityManager.SetComponentData(backup.Vehicle, backup.Lane);
                EntityManager.SetComponentData(backup.Vehicle, backup.Navigation);
                EntityManager.SetComponentData(backup.Vehicle, backup.Transform);
            }
        }

        /// <summary>The game's own two steps: undo the reversal, then put the vehicles on the lanes as for a new train.</summary>
        private void Place(Entity train, DynamicBuffer<LayoutElement> layout, float nose)
        {
            ComponentLookup<Train> trains = m_System.GetComponentLookup<Train>();
            ComponentLookup<ParkedTrain> parkedTrains = m_System.GetComponentLookup<ParkedTrain>();
            ComponentLookup<TrainCurrentLane> currentLanes = m_System.GetComponentLookup<TrainCurrentLane>();
            ComponentLookup<TrainNavigation> navigation = m_System.GetComponentLookup<TrainNavigation>();
            ComponentLookup<Transform> transforms = m_System.GetComponentLookup<Transform>();
            ComponentLookup<Curve> curves = m_System.GetComponentLookup<Curve>(true);
            ComponentLookup<ConnectionLane> connectionLanes = m_System.GetComponentLookup<ConnectionLane>(true);
            ComponentLookup<PrefabRef> prefabRefs = m_System.GetComponentLookup<PrefabRef>(true);
            ComponentLookup<TrainData> trainDatas = m_System.GetComponentLookup<TrainData>(true);

            VehicleUtils.ReverseTrain(train, layout, ref trains, ref currentLanes, ref navigation);
            using (var lanes = new NativeList<PathElement>(m_Lanes.Count, Allocator.Temp))
            {
                for (int i = 0; i < m_Lanes.Count; i++)
                    lanes.Add(new PathElement(m_Lanes[i].Lane, new float2(m_Lanes[i].RearEnd, i == 0 ? nose : m_Lanes[i].FrontEnd)));
                VehicleUtils.UpdateCarriageLocations(layout, lanes, ref trains, ref parkedTrains, ref currentLanes, ref navigation, ref transforms, ref curves, ref connectionLanes, ref prefabRefs, ref trainDatas);
            }
        }

        /// <summary>False if the lanes ended before the last bogie, so that vehicles overlap.</summary>
        private bool IsCoupled(DynamicBuffer<LayoutElement> layout)
        {
            float3 previous = default;
            float previousOverhang = 0f;
            for (int i = 0; i < layout.Length; i++)
            {
                TrainData data = DirectedTrainData(layout[i].m_Vehicle);
                TrainNavigation navigation = EntityManager.GetComponentData<TrainNavigation>(layout[i].m_Vehicle);
                float gap = previousOverhang + data.m_AttachOffsets.x - data.m_BogieOffsets.x;
                if (i != 0 && math.distance(previous, navigation.m_Front.m_Position) < gap - kCouplingTolerance)
                    return false;
                if (math.distance(navigation.m_Front.m_Position, navigation.m_Rear.m_Position) < math.csum(data.m_BogieOffsets) - kCouplingTolerance)
                    return false;
                previous = navigation.m_Rear.m_Position;
                previousOverhang = data.m_AttachOffsets.y - data.m_BogieOffsets.y;
            }
            return true;
        }

        /// <summary>
        /// The game remembers one lane between two neighbouring bogies. UpdateCarriageLocations leaves it out,
        /// and a bogie that follows later would cut the corner.
        /// </summary>
        private bool FillLaneCaches(DynamicBuffer<LayoutElement> layout)
        {
            for (int i = 0; i < layout.Length; i++)
            {
                TrainCurrentLane lane = EntityManager.GetComponentData<TrainCurrentLane>(layout[i].m_Vehicle);
                if (!FillLaneCache(lane.m_Front.m_Lane, lane.m_Rear.m_Lane, ref lane.m_FrontCache))
                    return false;
                if (i != layout.Length - 1)
                {
                    Entity next = EntityManager.GetComponentData<TrainCurrentLane>(layout[i + 1].m_Vehicle).m_Front.m_Lane;
                    if (!FillLaneCache(lane.m_Rear.m_Lane, next, ref lane.m_RearCache))
                        return false;
                }
                EntityManager.SetComponentData(layout[i].m_Vehicle, lane);
            }
            return true;
        }

        private bool FillLaneCache(Entity front, Entity rear, ref TrainBogieCache cache)
        {
            int frontIndex = m_Lanes.FindIndex(span => span.Lane == front);
            int between = m_Lanes.FindIndex(span => span.Lane == rear) - frontIndex - 1;
            if (between > 1)
                return false;
            if (between == 1)
            {
                LaneSpan span = m_Lanes[frontIndex + 1];
                cache = new TrainBogieCache(span.Lane, 0f) { m_CurvePosition = new float2(span.RearEnd, span.FrontEnd) };
            }
            return true;
        }

        /// <summary>Same rule as TransportTrainAISystem.UpdatePantograph.</summary>
        private void UpdatePantographs(DynamicBuffer<LayoutElement> layout)
        {
            bool raised = false;
            for (int i = 0; i < layout.Length; i++)
            {
                Entity vehicle = layout[i].m_Vehicle;
                Train train = EntityManager.GetComponentData<Train>(vehicle);
                Game.Prefabs.TrainFlags prefabFlags = DirectedTrainData(vehicle).m_TrainFlags;
                if (raised || (prefabFlags & Game.Prefabs.TrainFlags.Pantograph) == 0)
                {
                    train.m_Flags &= ~TrainFlags.Pantograph;
                }
                else
                {
                    train.m_Flags |= TrainFlags.Pantograph;
                    raised = (prefabFlags & Game.Prefabs.TrainFlags.MultiUnit) != 0;
                }
                EntityManager.SetComponentData(vehicle, train);
            }
        }

        /// <summary>Every lane lists the vehicles on it; other trains stop for them.</summary>
        private void UpdateLaneObjects()
        {
            foreach (VehicleBackup old in m_Backup)
            {
                RemoveLaneObject(old.Lane.m_Front.m_Lane, old.Vehicle);
                if (old.Lane.m_Rear.m_Lane != old.Lane.m_Front.m_Lane)
                    RemoveLaneObject(old.Lane.m_Rear.m_Lane, old.Vehicle);
            }
            foreach (VehicleBackup old in m_Backup)
            {
                TrainCurrentLane lane = EntityManager.GetComponentData<TrainCurrentLane>(old.Vehicle);
                TrainNavigationHelpers.GetCurvePositions(ref lane, out float2 front, out float2 rear);
                AddLaneObject(lane.m_Front.m_Lane, old.Vehicle, front);
                if (lane.m_Rear.m_Lane != lane.m_Front.m_Lane)
                    AddLaneObject(lane.m_Rear.m_Lane, old.Vehicle, rear);
            }
        }

        private void RemoveLaneObject(Entity lane, Entity vehicle)
        {
            if (EntityManager.HasBuffer<LaneObject>(lane))
                NetUtils.RemoveLaneObject(EntityManager.GetBuffer<LaneObject>(lane), vehicle);
        }

        private void AddLaneObject(Entity lane, Entity vehicle, float2 curvePosition)
        {
            if (EntityManager.HasBuffer<LaneObject>(lane))
                NetUtils.AddLaneObject(EntityManager.GetBuffer<LaneObject>(lane), vehicle, curvePosition);
        }

        /// <summary>
        /// The game draws vehicles between the last four stored positions. With the new place in all four,
        /// the vehicles change places at once instead of sliding through each other.
        /// </summary>
        private void UpdateFrames(DynamicBuffer<LayoutElement> layout)
        {
            for (int i = 0; i < layout.Length; i++)
            {
                Entity vehicle = layout[i].m_Vehicle;
                Transform transform = EntityManager.GetComponentData<Transform>(vehicle);
                TrainCurrentLane lane = EntityManager.GetComponentData<TrainCurrentLane>(vehicle);
                if (EntityManager.HasComponent<Moving>(vehicle))
                    EntityManager.SetComponentData(vehicle, new Moving());
                if (EntityManager.HasBuffer<TransformFrame>(vehicle))
                {
                    DynamicBuffer<TransformFrame> frames = EntityManager.GetBuffer<TransformFrame>(vehicle);
                    for (int j = 0; j < frames.Length; j++)
                    {
                        TransformFrame frame = frames[j];
                        frame.m_Position = transform.m_Position;
                        frame.m_Rotation = transform.m_Rotation;
                        frame.m_Velocity = default;
                        frames[j] = frame;
                    }
                }
                if (EntityManager.HasBuffer<TrainBogieFrame>(vehicle))
                {
                    DynamicBuffer<TrainBogieFrame> frames = EntityManager.GetBuffer<TrainBogieFrame>(vehicle);
                    for (int j = 0; j < frames.Length; j++)
                        frames[j] = new TrainBogieFrame { m_FrontLane = lane.m_Front.m_Lane, m_RearLane = lane.m_Rear.m_Lane };
                }
            }
        }
    }
}
