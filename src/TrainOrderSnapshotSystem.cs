using System;
using System.Collections.Generic;
using Game;
using Game.Common;
using Game.Pathfind;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;

namespace CS2LocomotiveAlwaysLeads
{
    /// <summary>State of one train just before the game's train AI runs.</summary>
    public struct TrainOrderSnapshot
    {
        public Entity First;
        /// <summary>The only sign of a reversal in a train of one vehicle.</summary>
        public bool FirstIsBackwards;
        public PathFlags PathState;
        public TrainLaneFlags FrontLaneFlags;
    }

    /// <summary>Remembers which vehicle leads each train, so that the departure system can see a reversal right after it happened.</summary>
    public sealed partial class TrainOrderSnapshotSystem : GameSystemBase
    {
        internal readonly Dictionary<Entity, TrainOrderSnapshot> Snapshots = new Dictionary<Entity, TrainOrderSnapshot>();

        private EntityQuery m_TrainQuery;

        // Same rhythm as TransportTrainAISystem.
        public override int GetUpdateInterval(SystemUpdatePhase phase) => 16;
        public override int GetUpdateOffset(SystemUpdatePhase phase) => 3;

        internal static EntityQueryDesc MovingTransportTrains()
        {
            return new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<TrainCurrentLane>(),
                    ComponentType.ReadOnly<LayoutElement>(),
                    ComponentType.ReadOnly<PathOwner>(),
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<PublicTransport>(),
                    ComponentType.ReadOnly<CargoTransport>(),
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>(),
                },
            };
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_TrainQuery = GetEntityQuery(MovingTransportTrains());
        }

        protected override void OnUpdate()
        {
            Snapshots.Clear();
            try
            {
                using (NativeArray<Entity> trains = m_TrainQuery.ToEntityArray(Allocator.Temp))
                {
                    foreach (Entity train in trains)
                    {
                        DynamicBuffer<LayoutElement> layout = EntityManager.GetBuffer<LayoutElement>(train, true);
                        if (layout.Length == 0)
                            continue;
                        Entity first = layout[0].m_Vehicle;
                        if (!EntityManager.HasComponent<TrainCurrentLane>(first))
                            continue;
                        Snapshots[train] = new TrainOrderSnapshot
                        {
                            First = first,
                            FirstIsBackwards = (EntityManager.GetComponentData<Train>(first).m_Flags & TrainFlags.Reversed) != 0,
                            PathState = EntityManager.GetComponentData<PathOwner>(train).m_State,
                            FrontLaneFlags = EntityManager.GetComponentData<TrainCurrentLane>(first).m_Front.m_LaneFlags,
                        };
                    }
                }
            }
            catch (Exception e)
            {
                Enabled = false;
                Snapshots.Clear();
                LocomotiveAlwaysLeadsMod.Log.Error(e, "Train snapshot switched itself off; the game is not affected");
            }
        }
    }
}