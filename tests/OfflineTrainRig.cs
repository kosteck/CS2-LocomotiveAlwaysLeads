using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Colossal.Collections;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.Simulation;
using Game.Vehicles;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using CargoTransport = Game.Vehicles.CargoTransport;
using ConnectionLane = Game.Net.ConnectionLane;
using PublicTransport = Game.Vehicles.PublicTransport;
using TrackLane = Game.Net.TrackLane;
using TrainFlags = Game.Vehicles.TrainFlags;
using Transform = Game.Objects.Transform;

/// <summary>Owner of the component lookups that the game's static methods and jobs need.</summary>
public partial class RigSystem : GameSystemBase
{
    protected override void OnUpdate() { }
}

/// <summary>
/// Tracks and trains with real geometry, and the game's own train jobs run by hand:
/// navigation, lane objects, reservations and movement. Plain .NET, no job system.
/// </summary>
public sealed class OfflineTrainRig
{
    private const BindingFlags kAny = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public readonly Dictionary<Entity, string> Names = new Dictionary<Entity, string>();
    /// <summary>The track under each train, in the order in which it was built.</summary>
    public readonly Dictionary<Entity, Entity[]> Tracks = new Dictionary<Entity, Entity[]>();

    private readonly RigSystem m_System;
    private uint m_MoveFrame;
    private int m_TrackCount;

    private EntityManager Entities => m_System.EntityManager;

    public OfflineTrainRig(World world)
    {
        m_System = world.GetOrCreateSystemManaged<RigSystem>();
    }

    public Entity Prefab(string name, bool engine, TrackTypes track, float2 attach, float2 bogies)
    {
        Entity prefab = Entities.CreateEntity();
        Entities.AddComponentData(prefab, new TrainData
        {
            m_TrackType = track,
            m_MaxSpeed = 40f,
            m_Acceleration = 2f,
            m_Braking = 2f,
            m_Turning = new float2(1.5f, 0.3f),
            m_AttachOffsets = attach,
            m_BogieOffsets = bogies,
            m_TrainFlags = engine ? Game.Prefabs.TrainFlags.Pantograph : 0,
        });
        Entities.AddComponentData(prefab, new ObjectGeometryData { m_Size = new float3(3f, 4f, math.csum(attach)) });
        if (engine)
            Entities.AddComponentData(prefab, new TrainEngineData(1, 1));
        Names[prefab] = name;
        return prefab;
    }

    /// <summary>A gently curved track of straight lanes. Every second lane is built in the opposite direction.</summary>
    public Entity[] CreateTrack(bool platform, params float[] lengths)
    {
        var lanes = new Entity[lengths.Length];
        Entity owner = Entities.CreateEntity();
        // Not further out than a real map, where floats would get too coarse.
        float3 position = new float3(0f, 0f, 2000f * (m_TrackCount++ % 20));
        for (int i = 0; i < lengths.Length; i++)
        {
            float angle = 0.02f * i;
            float3 end = position + lengths[i] * new float3(math.cos(angle), 0f, math.sin(angle));
            bool flipped = i % 2 == 1;
            lanes[i] = CreateLane(owner, i, position, end, flipped, platform ? TrackLaneFlags.Station : 0);
            position = end;
        }
        return lanes;
    }

    private Entity CreateLane(Entity owner, int index, float3 from, float3 to, bool flipped, TrackLaneFlags flags)
    {
        var start = new PathNode(owner, (ushort)index);
        var stop = new PathNode(owner, (ushort)(index + 1));
        Entity lane = Entities.CreateEntity();
        Entities.AddComponentData(lane, new Lane
        {
            m_StartNode = flipped ? stop : start,
            m_MiddleNode = new PathNode(owner, (ushort)(1000 + index)),
            m_EndNode = flipped ? start : stop,
        });
        Entities.AddComponentData(lane, new Curve
        {
            m_Bezier = NetUtils.StraightCurve(flipped ? to : from, flipped ? from : to),
            m_Length = math.distance(from, to),
        });
        Entities.AddComponentData(lane, new TrackLane { m_Flags = flags, m_SpeedLimit = 40f });
        Entities.AddBuffer<LaneObject>(lane);
        return lane;
    }

    /// <summary>A standing train at the far end of the track, first vehicle towards the end. noseGap: track left in front of it.</summary>
    public Entity CreateTrain(bool passenger, Entity[] track, float noseGap, params Entity[] prefabs)
    {
        var vehicles = new Entity[prefabs.Length];
        for (int i = 0; i < prefabs.Length; i++)
        {
            Entity vehicle = vehicles[i] = Entities.CreateEntity();
            Entities.AddComponentData(vehicle, new PrefabRef(prefabs[i]));
            // Every second vehicle stands the other way round, as some coaches do in the real train.
            Entities.AddComponentData(vehicle, new Train(i % 2 == 1 ? TrainFlags.Reversed : 0));
            Entities.AddComponentData(vehicle, new TrainNavigation());
            Entities.AddComponentData(vehicle, new TrainCurrentLane());
            Entities.AddComponentData(vehicle, new Transform(default, quaternion.identity));
            Entities.AddComponentData(vehicle, new Moving());
            Entities.AddComponentData(vehicle, new Controller(vehicles[0]));
            Entities.AddBuffer<Passenger>(vehicle);
            DynamicBuffer<TransformFrame> frames = Entities.AddBuffer<TransformFrame>(vehicle);
            for (int j = 0; j < 4; j++)
                frames.Add(default);
            DynamicBuffer<TrainBogieFrame> bogieFrames = Entities.AddBuffer<TrainBogieFrame>(vehicle);
            for (int j = 0; j < 4; j++)
                bogieFrames.Add(default);
        }
        Entity train = vehicles[0];
        Entities.AddComponentData(train, new PathOwner());
        Entities.AddComponentData(train, new Target());
        Entities.AddComponentData(train, new Blocker());
        Entities.AddBuffer<TrainNavigationLane>(train);
        Entities.AddBuffer<PathElement>(train);
        if (passenger)
            Entities.AddComponentData(train, new PublicTransport());
        else
            Entities.AddComponentData(train, new CargoTransport());
        DynamicBuffer<LayoutElement> layout = Entities.AddBuffer<LayoutElement>(train);
        foreach (Entity vehicle in vehicles)
            layout.Add(new LayoutElement(vehicle));
        Tracks[train] = track;

        using (var lanes = new NativeList<PathElement>(track.Length, Allocator.Temp))
        {
            for (int i = track.Length - 1; i >= 0; i--)
            {
                float2 delta = ForwardDelta(i);
                if (i == track.Length - 1)
                    delta.y = math.lerp(delta.y, delta.x, noseGap / Entities.GetComponentData<Curve>(track[i]).m_Length);
                lanes.Add(new PathElement(track[i], delta));
            }
            var trains = m_System.GetComponentLookup<Train>();
            var parked = m_System.GetComponentLookup<ParkedTrain>();
            var currentLanes = m_System.GetComponentLookup<TrainCurrentLane>();
            var navigation = m_System.GetComponentLookup<TrainNavigation>();
            var transforms = m_System.GetComponentLookup<Transform>();
            var curves = m_System.GetComponentLookup<Curve>();
            var connections = m_System.GetComponentLookup<ConnectionLane>();
            var prefabRefs = m_System.GetComponentLookup<PrefabRef>();
            var trainDatas = m_System.GetComponentLookup<TrainData>();
            VehicleUtils.UpdateCarriageLocations(layout, lanes, ref trains, ref parked, ref currentLanes, ref navigation, ref transforms, ref curves, ref connections, ref prefabRefs, ref trainDatas);
        }
        for (int i = 0; i < vehicles.Length; i++)
        {
            TrainCurrentLane lane = Entities.GetComponentData<TrainCurrentLane>(vehicles[i]);
            FillCache(track, lane.m_Front.m_Lane, lane.m_Rear.m_Lane, ref lane.m_FrontCache);
            if (i != vehicles.Length - 1)
                FillCache(track, lane.m_Rear.m_Lane, Entities.GetComponentData<TrainCurrentLane>(vehicles[i + 1]).m_Front.m_Lane, ref lane.m_RearCache);
            Entities.SetComponentData(vehicles[i], lane);
            TrainNavigationHelpers.GetCurvePositions(ref lane, out float2 front, out float2 rear);
            NetUtils.AddLaneObject(Entities.GetBuffer<LaneObject>(lane.m_Front.m_Lane), vehicles[i], front);
            if (lane.m_Rear.m_Lane != lane.m_Front.m_Lane)
                NetUtils.AddLaneObject(Entities.GetBuffer<LaneObject>(lane.m_Rear.m_Lane), vehicles[i], rear);
        }
        return train;
    }

    /// <summary>Curve positions of a lane passed towards the far end. Odd lanes are built backwards.</summary>
    private static float2 ForwardDelta(int index)
    {
        return index % 2 == 1 ? new float2(1f, 0f) : new float2(0f, 1f);
    }

    private static void FillCache(Entity[] track, Entity front, Entity rear, ref TrainBogieCache cache)
    {
        int index = Array.IndexOf(track, front);
        if (index - Array.IndexOf(track, rear) == 2)
            cache = new TrainBogieCache(track[index - 1], 0f) { m_CurvePosition = ForwardDelta(index - 1) };
    }

    /// <summary>The path the game finds for the way out: from the last bogie back to the start of the track.</summary>
    public void SetDeparturePath(Entity train)
    {
        Entity[] track = Tracks[train];
        Entity[] vehicles = Layout(train);
        TrainBogieLane last = Entities.GetComponentData<TrainCurrentLane>(vehicles[vehicles.Length - 1]).m_Rear;
        DynamicBuffer<PathElement> path = Entities.GetBuffer<PathElement>(train);
        path.Clear();
        for (int i = Array.IndexOf(track, last.m_Lane); i >= 0; i--)
        {
            float2 delta = ForwardDelta(i).yx;
            if (track[i] == last.m_Lane)
                delta.x = last.m_CurvePosition.y;
            path.Add(new PathElement(track[i], delta));
        }
    }

    /// <summary>
    /// The way out leaves the track over a switch, gap metres ahead of the last bogie. The train came over that switch,
    /// so its last lane starts there. The train's route goes on to the branch.
    /// </summary>
    public void SetBranchPath(Entity train, float gap)
    {
        Entity[] track = Tracks[train];
        Entity[] vehicles = Layout(train);
        TrainBogieLane last = Entities.GetComponentData<TrainCurrentLane>(vehicles[vehicles.Length - 1]).m_Rear;
        Curve curve = Entities.GetComponentData<Curve>(last.m_Lane);
        float2 way = ForwardDelta(Array.IndexOf(track, last.m_Lane)).yx;
        float exit = math.clamp(last.m_CurvePosition.y + (way.y - way.x) * gap / curve.m_Length, 0f, 1f);
        foreach (Entity vehicle in vehicles)
        {
            TrainCurrentLane lane = Entities.GetComponentData<TrainCurrentLane>(vehicle);
            if (lane.m_Front.m_Lane == last.m_Lane)
                lane.m_Front.m_CurvePosition.x = exit;
            if (lane.m_Rear.m_Lane == last.m_Lane)
                lane.m_Rear.m_CurvePosition.x = exit;
            Entities.SetComponentData(vehicle, lane);
        }

        float3 start = MathUtils.Position(curve.m_Bezier, exit);
        float3 direction = math.normalize(MathUtils.Position(curve.m_Bezier, way.y) - MathUtils.Position(curve.m_Bezier, way.x));
        float3 side = new float3(-direction.z, 0f, direction.x);
        float3 end = start + 60f * (direction * math.cos(0.06f) + side * math.sin(0.06f));
        Entity owner = Entities.CreateEntity();
        Entity near = CreateLane(owner, 0, start, end, false, 0);
        Entity far = CreateLane(owner, 1, end, end + 10f * (end - start), false, 0);
        Tracks[train] = track.Concat(new[] { near, far }).ToArray();
        DynamicBuffer<PathElement> path = Entities.GetBuffer<PathElement>(train);
        path.Clear();
        path.Add(new PathElement(near, new float2(0f, 1f)));
        path.Add(new PathElement(far, new float2(0f, 1f)));
    }

    /// <summary>The route goes on in the direction in which the first vehicle points, over new track.</summary>
    public void SetPathAhead(Entity train)
    {
        Entity[] track = Tracks[train];
        TrainBogieLane front = Entities.GetComponentData<TrainCurrentLane>(Layout(train)[0]).m_Front;
        Curve curve = Entities.GetComponentData<Curve>(front.m_Lane);
        float2 way = ForwardDelta(Array.IndexOf(track, front.m_Lane));
        float3 end = MathUtils.Position(curve.m_Bezier, way.y);
        float3 direction = math.normalize(end - MathUtils.Position(curve.m_Bezier, way.x));
        Entity next = CreateLane(Entities.CreateEntity(), 0, end, end + 600f * direction, false, 0);
        Tracks[train] = track.Concat(new[] { next }).ToArray();
        foreach (Entity vehicle in Layout(train))
        {
            TrainCurrentLane lane = Entities.GetComponentData<TrainCurrentLane>(vehicle);
            if (lane.m_Front.m_Lane == front.m_Lane)
                lane.m_Front.m_CurvePosition.w = way.y;
            if (lane.m_Rear.m_Lane == front.m_Lane)
                lane.m_Rear.m_CurvePosition.w = way.y;
            Entities.SetComponentData(vehicle, lane);
        }
        DynamicBuffer<PathElement> path = Entities.GetBuffer<PathElement>(train);
        path.Clear();
        path.Add(new PathElement(next, new float2(0f, 1f)));
    }

    /// <summary>The game keeps the next lanes in a second list. At a "return" point the way out already starts there.</summary>
    public void MoveFirstPathLaneToNavigation(Entity train)
    {
        PathElement first = Entities.GetBuffer<PathElement>(train)[0];
        Entities.GetBuffer<TrainNavigationLane>(train).Add(new TrainNavigationLane { m_Lane = first.m_Target, m_CurvePosition = first.m_TargetDelta });
        PathOwner path = Entities.GetComponentData<PathOwner>(train);
        path.m_ElementIndex = 1;
        Entities.SetComponentData(train, path);
    }

    /// <summary>One simulation step of the game's train code, without the train AI.</summary>
    public void DriveStep()
    {
        var laneActions = new NativeParallelQueue<LaneObjectAction>(Allocator.TempJob);
        var treeActions = new NativeQueue<TreeObjectAction>(Allocator.TempJob);
        var effects = new NativeQueue<TrainNavigationHelpers.LaneEffects>(Allocator.TempJob);
        var signals = new NativeQueue<TrainNavigationHelpers.LaneSignal>(Allocator.TempJob);
        object navigation = CreateJob(typeof(TrainNavigationSystem), "UpdateNavigationJob");
        SetField(navigation, "m_LaneObjectBuffer", new LaneObjectCommandBuffer(laneActions.AsWriter(), treeActions.AsParallelWriter()));
        SetField(navigation, "m_LaneEffects", effects.AsParallelWriter());
        SetField(navigation, "m_LaneSignals", signals.AsParallelWriter());
        RunOnChunks((IJobChunk)navigation, ComponentType.ReadWrite<LayoutElement>(), ComponentType.ReadWrite<TrainNavigationLane>());

        object laneObjects = CreateJob(typeof(LaneObjectUpdater), "UpdateLaneObjectsJob");
        SetField(laneObjects, "m_LaneActions", laneActions.AsReader());
        MethodInfo execute = laneObjects.GetType().GetMethod("Execute", kAny);
        for (int i = 0; i < laneActions.HashRange; i++)
            execute.Invoke(laneObjects, new object[] { i });

        using (EntityQuery query = Entities.CreateEntityQuery(ComponentType.ReadWrite<LayoutElement>(), ComponentType.ReadWrite<TrainNavigationLane>()))
        using (NativeArray<ArchetypeChunk> chunks = query.ToArchetypeChunkArray(Allocator.Temp))
        using (var list = new NativeList<ArchetypeChunk>(chunks.Length, Allocator.Temp))
        {
            foreach (ArchetypeChunk chunk in chunks)
                list.Add(chunk);
            object reservations = CreateJob(typeof(TrainNavigationSystem), "UpdateLaneReservationsJob");
            SetField(reservations, "m_Chunks", list);
            reservations.GetType().GetMethod("Execute", kAny, null, Type.EmptyTypes, null).Invoke(reservations, null);
        }

        object move = CreateJob(typeof(TrainMoveSystem), "UpdateTransformDataJob");
        SetField(move, "m_TransformFrameIndex", m_MoveFrame++ % 4);
        RunOnChunks((IJobChunk)move, ComponentType.ReadWrite<Train>(), ComponentType.ReadWrite<TrainNavigation>());

        laneActions.Dispose();
        treeActions.Dispose();
        effects.Dispose();
        signals.Dispose();
    }

    private void RunOnChunks(IJobChunk job, params ComponentType[] types)
    {
        using (EntityQuery query = Entities.CreateEntityQuery(types))
        using (NativeArray<ArchetypeChunk> chunks = query.ToArchetypeChunkArray(Allocator.Temp))
        {
            v128 mask = default;
            foreach (ArchetypeChunk chunk in chunks)
                job.Execute(chunk, 0, false, mask);
        }
    }

    /// <summary>A private job of the game with all its component access filled in.</summary>
    private object CreateJob(Type owner, string name)
    {
        object job = Activator.CreateInstance(owner.GetNestedType(name, kAny));
        foreach (FieldInfo field in job.GetType().GetFields(kAny))
        {
            Type type = field.FieldType;
            if (type == typeof(EntityTypeHandle))
                field.SetValue(job, m_System.GetEntityTypeHandle());
            else if (type == typeof(EntityStorageInfoLookup))
                field.SetValue(job, m_System.GetEntityStorageInfoLookup());
            else if (type.IsGenericType && type.Assembly == typeof(EntityManager).Assembly)
                field.SetValue(job, Access("Get" + type.Name.Substring(0, type.Name.IndexOf('`')), type.GetGenericArguments()[0]));
        }
        return job;
    }

    private object Access(string method, Type component)
    {
        return typeof(SystemBase).GetMethods(kAny | BindingFlags.FlattenHierarchy)
            .First(m => m.Name == method && m.IsGenericMethodDefinition && m.GetParameters().Length == 1)
            .MakeGenericMethod(component).Invoke(m_System, new object[] { false });
    }

    private static void SetField(object job, string name, object value)
    {
        job.GetType().GetField(name, kAny).SetValue(job, value);
    }

    public Entity[] Layout(Entity train)
    {
        DynamicBuffer<LayoutElement> layout = Entities.GetBuffer<LayoutElement>(train, true);
        var vehicles = new Entity[layout.Length];
        for (int i = 0; i < vehicles.Length; i++)
            vehicles[i] = layout[i].m_Vehicle;
        return vehicles;
    }

    public void DestroyTrain(Entity train)
    {
        foreach (Entity vehicle in Layout(train))
            Entities.DestroyEntity(vehicle);
    }

    public float3 Position(Entity vehicle) => Entities.GetComponentData<Transform>(vehicle).m_Position;

    /// <summary>Largest difference between the real and the right distance of two neighbouring bogies.</summary>
    public float WorstCouplingError(Entity train)
    {
        float worst = 0f, overhang = 0f;
        float3 previous = default;
        bool first = true;
        foreach (Entity vehicle in Layout(train))
        {
            TrainData data = Entities.GetComponentData<TrainData>(Entities.GetComponentData<PrefabRef>(vehicle).m_Prefab);
            if ((Entities.GetComponentData<Train>(vehicle).m_Flags & TrainFlags.Reversed) != 0)
            {
                data.m_AttachOffsets = data.m_AttachOffsets.yx;
                data.m_BogieOffsets = data.m_BogieOffsets.yx;
            }
            TrainNavigation navigation = Entities.GetComponentData<TrainNavigation>(vehicle);
            if (!first)
                worst = math.max(worst, math.abs(math.distance(previous, navigation.m_Front.m_Position) - (overhang + data.m_AttachOffsets.x - data.m_BogieOffsets.x)));
            worst = math.max(worst, math.abs(math.distance(navigation.m_Front.m_Position, navigation.m_Rear.m_Position) - math.csum(data.m_BogieOffsets)));
            previous = navigation.m_Rear.m_Position;
            overhang = data.m_AttachOffsets.y - data.m_BogieOffsets.y;
            first = false;
        }
        return worst;
    }

    /// <summary>Largest distance between a bogie and the lane it is said to be on.</summary>
    public float WorstTrackError(Entity train)
    {
        float worst = 0f;
        foreach (Entity vehicle in Layout(train))
        {
            TrainCurrentLane lane = Entities.GetComponentData<TrainCurrentLane>(vehicle);
            TrainNavigation navigation = Entities.GetComponentData<TrainNavigation>(vehicle);
            worst = math.max(worst, math.distance(navigation.m_Front.m_Position, PointOnLane(lane.m_Front)));
            worst = math.max(worst, math.distance(navigation.m_Rear.m_Position, PointOnLane(lane.m_Rear)));
        }
        return worst;
    }

    private float3 PointOnLane(TrainBogieLane bogie)
    {
        return MathUtils.Position(Entities.GetComponentData<Curve>(bogie.m_Lane).m_Bezier, bogie.m_CurvePosition.y);
    }

    /// <summary>
    /// Null if the lanes list exactly the vehicles that stand on them. Positions are compared only for standing trains:
    /// on a lane just entered the game itself rounds them while the train drives.
    /// </summary>
    public string LaneObjectProblem(Entity train, bool withPositions)
    {
        var expected = new List<string>();
        Entity[] vehicles = Layout(train);
        foreach (Entity vehicle in vehicles)
        {
            TrainCurrentLane lane = Entities.GetComponentData<TrainCurrentLane>(vehicle);
            TrainNavigationHelpers.GetCurvePositions(ref lane, out float2 front, out float2 rear);
            expected.Add(lane.m_Front.m_Lane + " " + vehicle + (withPositions ? " " + front : ""));
            if (lane.m_Rear.m_Lane != lane.m_Front.m_Lane)
                expected.Add(lane.m_Rear.m_Lane + " " + vehicle + (withPositions ? " " + rear : ""));
        }
        var actual = new List<string>();
        foreach (Entity lane in Tracks[train])
        {
            DynamicBuffer<LaneObject> objects = Entities.GetBuffer<LaneObject>(lane, true);
            for (int i = 0; i < objects.Length; i++)
            {
                if (vehicles.Contains(objects[i].m_LaneObject))
                    actual.Add(lane + " " + objects[i].m_LaneObject + (withPositions ? " " + objects[i].m_CurvePosition : ""));
            }
        }
        expected.Sort(StringComparer.Ordinal);
        actual.Sort(StringComparer.Ordinal);
        return expected.SequenceEqual(actual) ? null : "expected " + string.Join("; ", expected) + " but lanes list " + string.Join("; ", actual);
    }
}
