using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CS2LocomotiveAlwaysLeads;
using Game;
using Game.Creatures;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Simulation;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;
using PublicTransport = Game.Vehicles.PublicTransport;

/// <summary>Stands in for the game's train AI: calls the game's own ReverseTrain at the moment the AI would.</summary>
public partial class ReverseTrainTestSystem : GameSystemBase
{
    public Entity Train;
    public int Updates;

    public override int GetUpdateInterval(SystemUpdatePhase phase) => 16;
    public override int GetUpdateOffset(SystemUpdatePhase phase) => 3;

    protected override void OnUpdate()
    {
        Updates++;
        if (Train == Entity.Null)
            return;
        PathOwner path = EntityManager.GetComponentData<PathOwner>(Train);
        VehicleUtils.ResetUpdatedPath(ref path);
        EntityManager.SetComponentData(Train, path);
        var trains = GetComponentLookup<Train>();
        var lanes = GetComponentLookup<TrainCurrentLane>();
        var navigation = GetComponentLookup<TrainNavigation>();
        VehicleUtils.ReverseTrain(Train, EntityManager.GetBuffer<LayoutElement>(Train), ref trains, ref lanes, ref navigation);
        Train = Entity.Null;
    }
}

/// <summary>Plain .NET test; started by tests/offline/cs2-build-and-run-offline-train-test.ps1.</summary>
public static class TrainDepartureOfflineTest
{
    private const string kEngine = "BR182-GenericPassengerEngine01";

    private static EntityManager s_Entities;
    private static UpdateSystem s_Update;
    private static ReverseTrainTestSystem s_Reverser;
    private static readonly List<string> s_Log = new List<string>();
    private static int s_Failures;
    private static uint s_Frame;
    private static int s_TurnedLines, s_FollowUpLines;
    private static OfflineTrainRig s_Rig;
    private static Entity s_Engine, s_Coach;
    private static bool s_Details = true;
    private static TrainTurnMode s_Mode = TrainTurnMode.AllTrainsAndTrams;

    public static int Run()
    {
        const BindingFlags any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        // Every game system subscribes to GameManager events when created; an empty instance is enough for that.
        Type manager = typeof(Game.SceneFlow.GameManager);
        manager.GetFields(any).Single(f => f.FieldType == manager)
            .SetValue(null, System.Runtime.Serialization.FormatterServices.GetUninitializedObject(manager));

        OptionTextsTest();
        Check("no list before the file is read", !TrainTypeExceptions.IsLoaded);
        TrainTypeExceptions.Mod.Load(ExceptionsPath);

        var world = new World("cs2-locomotive-offline-test");
        s_Entities = world.EntityManager;
        s_Rig = new OfflineTrainRig(world);
        s_Update = world.GetOrCreateSystemManaged<UpdateSystem>();
        // The real AI needs a whole city, so it only marks the place in the update order here.
        s_Update.UpdateAt<TransportTrainAISystem>(SystemUpdatePhase.GameSimulation);
        world.GetExistingSystemManaged<TransportTrainAISystem>().Enabled = false;
        // Registered first, so it runs between the AI and the mod's system.
        s_Update.UpdateAfter<ReverseTrainTestSystem, TransportTrainAISystem>(SystemUpdatePhase.GameSimulation);
        LocomotiveAlwaysLeadsMod.RegisterSystems(s_Update);
        world.GetOrCreateSystemManaged<SimulationSystem>();
        s_Reverser = world.GetExistingSystemManaged<ReverseTrainTestSystem>();
        var log = world.GetExistingSystemManaged<TrainDepartureSystem>();
        log.DetailsWanted = () => s_Details;
        log.Write = log.WriteDetail = line =>
        {
            s_Log.Add(line);
            if (!line.StartsWith("SUMMARY") && line.Contains(" | " + TrainTurner.Turned + " | "))
                s_TurnedLines++;
            if (line.StartsWith("AFTER TURN"))
                s_FollowUpLines++;
        };
        log.Mode = () => s_Mode;
        log.PrefabName = prefab => s_Rig.Names[prefab];

        // Lengths close to a Taurus and a UIC-X coach. Bogies are off-centre, so a mix-up of front and rear shows.
        float2 engineAttach = new float2(9.6f, 9.6f), engineBogies = new float2(4.6f, 5.2f);
        float2 coachAttach = new float2(13.2f, 13.2f), coachBogies = new float2(9.3f, 9.7f);
        s_Engine = s_Rig.Prefab(kEngine, true, TrackTypes.Train, engineAttach, engineBogies);
        s_Coach = s_Rig.Prefab("Coach", false, TrackTypes.Train, coachAttach, coachBogies);
        Entity tramFront = s_Rig.Prefab("Tram front", true, TrackTypes.Tram, engineAttach, engineBogies);
        Entity tramCar = s_Rig.Prefab("Tram car", false, TrackTypes.Tram, engineAttach, engineBogies);
        Entity metroFront = s_Rig.Prefab("Metro front", true, TrackTypes.Subway, engineAttach, engineBogies);
        Entity metroCar = s_Rig.Prefab("Metro car", false, TrackTypes.Subway, engineAttach, engineBogies);

        Entity taurus = PlatformTrain(s_Engine, s_Coach, s_Coach, s_Coach);
        AddPassengers(taurus, 1);
        Step();
        Check("train type logged once", s_Log.Count == 1 && s_Log[0].Contains("TRAIN TYPE | " + kEngine + " | train | engine: yes"));
        s_Log.Clear();
        Step();
        Check("no reversal, no line", s_Log.Count == 0);

        Expect("terminus", taurus, PathFlags.Updated, TrainTurner.Turned + " | cause: new path | place: platform, 8/8 bogies",
            "passengers 2, not ready 1, exiting 1", "lane gaps 0", "previous reversal: none",
            "now leading to rear: [ENGINE] " + kEngine + " + Coach (backwards) + Coach + Coach (backwards)");
        Expect("reversed again at once", taurus, PathFlags.Updated, "not turned: turned a moment ago", "previous reversal: 32 frames ago",
            "now leading to rear: Coach + Coach (backwards) + Coach + [ENGINE] " + kEngine + " (backwards)");
        Expect("reversed back", taurus, PathFlags.Updated, "leave: engine already leads", "now leading to rear: [ENGINE] " + kEngine + " + Coach (backwards)");

        Entity onOpenTrack = s_Rig.CreateTrain(true, s_Rig.CreateTrack(false, 200f), 5f, s_Engine, s_Coach, s_Coach);
        TrainCurrentLane front = s_Entities.GetComponentData<TrainCurrentLane>(onOpenTrack);
        front.m_Front.m_LaneFlags |= TrainLaneFlags.Return | TrainLaneFlags.EndReached;
        s_Entities.SetComponentData(onOpenTrack, front);
        Expect("return point away from a platform", onOpenTrack, 0, TrainTurner.Turned + " | cause: return point | place: elsewhere, 0/6 bogies");

        Expect("engine at both ends", PlatformTrain(s_Engine, s_Coach, s_Engine), PathFlags.Updated, "leave: engine at both ends");
        Expect("two locomotives in front", PlatformTrain(s_Engine, s_Engine, s_Coach, s_Coach), PathFlags.Updated, TrainTurner.Turned,
            "[ENGINE] " + kEngine + " + [ENGINE] " + kEngine + " (backwards) + Coach + Coach (backwards)");

        Entity boarding = PlatformTrain(s_Engine, s_Coach);
        s_Entities.SetComponentData(boarding, new PublicTransport { m_State = PublicTransportFlags.Boarding });
        Expect("still boarding", boarding, PathFlags.Updated, "skip: still boarding");

        Entity moving = PlatformTrain(s_Engine, s_Coach);
        SetSpeed(moving, 5f);
        Expect("moving", moving, PathFlags.Updated, "skip: train is moving", "speed 5.00");

        Entity broken = PlatformTrain(s_Engine, s_Coach);
        TrainCurrentLane away = s_Entities.GetComponentData<TrainCurrentLane>(s_Rig.Layout(broken)[1]);
        away.m_Rear.m_Lane = s_Rig.CreateTrack(true, 50f)[0];
        s_Entities.SetComponentData(s_Rig.Layout(broken)[1], away);
        Expect("lanes not connected", broken, PathFlags.Updated, "skip: lanes under the train are not connected", "lane gaps 1");

        Entity cargo = s_Rig.CreateTrain(false, s_Rig.CreateTrack(true, 200f), 5f, s_Engine, s_Coach);
        Expect("cargo", cargo, PathFlags.Updated, TrainTurner.Turned, "state: cargo");

        Expect("tram", PlatformTrain(tramFront, tramCar, tramCar), PathFlags.Updated, TrainTurner.Turned, "| tram ", "now leading to rear: [ENGINE] Tram front");
        Entity metro = PlatformTrain(metroFront, metroCar);
        Step();
        s_Log.Clear();
        Reverse(metro, PathFlags.Updated);
        Step();
        Check("metro ignored", s_Log.Count == 0 && s_Rig.Layout(metro)[1] == metro);

        ExceptionsTest();
        ReloadExceptionsTest();
        PlayerExceptionsTest();
        ModeTest();
        RefusedTurnTest();
        StandingTrainTest();
        NoRoomTest();
        SummaryAndReadOnlyTest(taurus);
        QuietLogTest();

        foreach (Entity train in s_Rig.Tracks.Keys.ToArray())
            s_Rig.DestroyTrain(train);
        TurnAndDriveTest("one long lane", 5f, 400f);
        TurnAndDriveTest("several lanes", 5f, 150f, 90f, 70f, 60f);
        TurnAndDriveTest("short lanes", 5f, 200f, 12f, 12f, 12f, 12f, 12f, 12f, 12f, 12f, 12f, 12f, 12f, 12f, 12f, 12f);
        TurnAndDriveTest("nose at the buffer stop", 0f, 300f, 80f);
        TurnAndDriveTest("at a return point", Departure.ReturnPoint, 0f, 5f, 150f, 90f, 70f, 60f);
        for (float length = 60f; length < 90f; length += 2.5f)
            TurnAndDriveTest("last lane of " + length + " m", 3f, 300f, length);
        foreach (float gap in new[] { 0f, 1f, 3f })
        {
            TurnAndDriveTest("branch, one lane, gap " + gap, Departure.Branch, gap, 5f, 400f);
            TurnAndDriveTest("branch, several lanes, gap " + gap, Departure.Branch, gap, 5f, 150f, 90f, 70f, 60f);
            TurnAndDriveTest("branch, buffer stop, gap " + gap, Departure.Branch, gap, 0f, 300f, 80f);
            for (float length = 84f; length < 96f; length += 1f)
                TurnAndDriveTest("branch, last lane of " + length + " m, gap " + gap, Departure.Branch, gap, 3f, 300f, length);
        }
        for (float length = 84f; length < 100f; length += 2f)
            StandingTrainDrivesOnTest("rest of " + length + " m", 3f, 300f, length);
        StandingTrainDrivesOnTest("one long lane", 0f, 400f);
        StandingTrainDrivesOnTest("several lanes", 1f, 150f, 90f, 70f, 60f);

        SingleCarDrivesTest("one lane", 5f, 400f);
        SingleCarDrivesTest("several lanes", 5f, 150f, 12f, 60f);
        SingleCarDrivesTest("car across two lanes", 0f, 300f, 12f);
        TwoTinyLanesBetweenBogiesTest();
        // Lanes shorter than the overhang in front of the new leading bogie.
        for (float length = 94f; length < 98f; length += 0.5f)
        {
            TurnAndDriveTest("tiny lanes, rest of " + length + " m", Departure.Straight, 0f, 3f, 300f, 2f, 2f, length);
            TurnAndDriveTest("branch, tiny lanes, rest of " + length + " m", Departure.Branch, 0f, 3f, 300f, 2f, 2f, length);
        }

        SwitchedOffTest(log);

        Console.WriteLine("TEST SUMMARY failures=" + s_Failures);
        return s_Failures == 0 ? 0 : 1;
    }

    private static Entity PlatformTrain(params Entity[] prefabs)
    {
        return s_Rig.CreateTrain(true, s_Rig.CreateTrack(true, 200f), 5f, prefabs);
    }

    private static Entity SingleCar(string name)
    {
        return s_Rig.Prefab(name, true, TrackTypes.Tram, new float2(7.6f, 7.6f), new float2(3.1f, 3.3f));
    }

    private static bool IsBackwards(Entity vehicle) => (s_Entities.GetComponentData<Train>(vehicle).m_Flags & TrainFlags.Reversed) != 0;

    private static void OptionTextsTest()
    {
        Dictionary<string, Dictionary<string, string>> languages = OptionTexts.Load();
        Check("option texts: English and Polish", languages.ContainsKey("pl-PL") && languages.ContainsKey(OptionTexts.FallbackLanguage), string.Join(", ", languages.Keys));
        // Without its constructor, which needs the game; the names of the texts do not depend on it.
        var settings = (LocomotiveAlwaysLeadsSettings)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(LocomotiveAlwaysLeadsSettings));
        ICollection<string> known = settings.TextIds().Keys;
        foreach (KeyValuePair<string, Dictionary<string, string>> language in languages)
        {
            string[] wrong = known.Except(language.Value.Keys).Select(k => "missing " + k).Concat(language.Value.Keys.Except(known).Select(k => "unknown " + k)).ToArray();
            Check("option texts complete: " + language.Key, wrong.Length == 0 && language.Value.Values.All(t => !string.IsNullOrWhiteSpace(t)), string.Join(", ", wrong));
            Check("size of the list in the text: " + language.Key, language.Value["ExceptionsStatusValue"].Contains("{0}") && language.Value["ExceptionsStatusValue"].Contains("{1}"));
        }
    }

    /// <summary>After an error the mod leaves the trains alone, and starts again with the next city.</summary>
    private static void SwitchedOffTest(TrainDepartureSystem departures)
    {
        TrainOrderSnapshotSystem snapshots = departures.World.GetExistingSystemManaged<TrainOrderSnapshotSystem>();
        Exception reported = null;
        Action<Exception> writeError = departures.WriteError;
        Func<Entity, string> names = departures.PrefabName;
        departures.WriteError = e => reported = e;
        departures.PrefabName = prefab => throw new InvalidOperationException("test");
        Entity train = PlatformTrain(s_Rig.Prefab("Error test engine", true, TrackTypes.Train, new float2(9.6f, 9.6f), new float2(4.6f, 5.2f)), s_Coach);
        Entity engine = s_Rig.Layout(train)[0];
        Step();
        Check("error: reported, both systems off", reported is InvalidOperationException && !departures.Enabled && !snapshots.Enabled);
        departures.PrefabName = names;
        Reverse(train, PathFlags.Updated);
        Step();
        Check("after an error: the train stays as the game left it", s_Rig.Layout(train)[0] != engine);
        typeof(TrainDepartureSystem).GetMethod("OnGamePreload", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(departures, new object[] { default(Colossal.Serialization.Entities.Purpose), default(GameMode) });
        Check("next city: both systems on", departures.Enabled && snapshots.Enabled);
        // It still stands there with the engine at the rear.
        Step();
        Check("next city: trains are turned again", s_Rig.Layout(train)[0] == engine, string.Join(" / ", s_Log));
        departures.WriteError = writeError;
    }

    /// <summary>The normal log level: trains are turned, but single cases are not logged.</summary>
    private static void QuietLogTest()
    {
        s_Details = false;
        s_Log.Clear();
        Entity train = PlatformTrain(s_Engine, s_Coach, s_Coach);
        Entity engine = s_Rig.Layout(train)[0];
        Step();
        Reverse(train, PathFlags.Updated);
        Step();
        Check("turned without a line in the log", s_Rig.Layout(train)[0] == engine && s_Log.Count == 0, string.Join(" / ", s_Log));
        for (int i = 0; i < 1024; i++)
            Step();
        Check("no summary, cost or follow-up line", s_Log.Count == 0, string.Join(" / ", s_Log));
        s_Details = true;
    }

    private static void ExceptionsTest()
    {
        Check("list of exceptions: 51 types never turned, four always, none in both lists", TrainTypeExceptions.Mod.NeverTurnedCount == 51 && TrainTypeExceptions.Mod.AlwaysTurnedCount == 4 && TrainTypeExceptions.Mod.NamesInBothSections().Count == 0);
        Entity listedFront = s_Rig.Prefab("BR412-GenericEngineCar04-X", true, TrackTypes.Train, new float2(9.6f, 9.6f), new float2(4.6f, 5.2f));
        Entity listed = PlatformTrain(listedFront, s_Coach, s_Coach);
        Expect("type on the list of exceptions", listed, PathFlags.Updated, "leave: on the list of exceptions");
        s_Log.Clear();
        for (int i = 0; i < 5; i++)
            Step();
        Check("type on the list: stays as the game left it, no further line", s_Log.Count == 0 && s_Rig.Layout(listed)[2] == listed, string.Join(" || ", s_Log));
        Expect("type on the list, engine in front again", listed, PathFlags.Updated, "leave: engine already leads");
        Expect("similar name, not on the list", PlatformTrain(s_Rig.Prefab("BR412-GenericEngineCar04-Y", true, TrackTypes.Train, new float2(9.6f, 9.6f), new float2(4.6f, 5.2f)), s_Coach),
            PathFlags.Updated, TrainTurner.Turned);

        Entity car = PlatformTrain(SingleCar("komurkaTatraT3SU"));
        Expect("single car with one cab", car, PathFlags.Updated, TrainTurner.Turned + " | cause: new path", "2/2 bogies", "| tram ", "now leading to rear: [ENGINE] komurkaTatraT3SU");
        Check("single car with one cab: front leads", !IsBackwards(car));

        Expect("second single car with one cab", PlatformTrain(SingleCar("komurkaTatraT6C5")), PathFlags.Updated, TrainTurner.Turned + " | cause: new path");

        Entity other = PlatformTrain(SingleCar("Single car not on the list"));
        Step();
        s_Log.Clear();
        Reverse(other, PathFlags.Updated);
        Check("other single car: left alone, no line", s_Log.Count == 0 && IsBackwards(other), string.Join(" || ", s_Log));
    }

    private static string ExceptionsPath => Path.Combine(Path.GetDirectoryName(typeof(TrainDepartureOfflineTest).Assembly.Location), TrainTypeExceptions.FileName);

    /// <summary>The file is changed and read again while trains run, then damaged in several ways.</summary>
    private static void ReloadExceptionsTest()
    {
        string path = Path.Combine(Path.GetDirectoryName(ExceptionsPath), "cs2-changed-exceptions.json");
        Entity front = s_Rig.Prefab("Reload test engine", true, TrackTypes.Train, new float2(9.6f, 9.6f), new float2(4.6f, 5.2f));
        Entity train = PlatformTrain(front, s_Coach);
        Entity carType = SingleCar("Reload test car");
        Entity car = PlatformTrain(carType);
        // Metro trains are left alone by default. "Both lists" stands in both, "Two engines" has an engine at both ends.
        Entity metroType = s_Rig.Prefab("Reload test metro", true, TrackTypes.Subway, new float2(9.6f, 9.6f), new float2(4.6f, 5.2f));
        Entity twoEnginesType = s_Rig.Prefab("Two engines", true, TrackTypes.Subway, new float2(9.6f, 9.6f), new float2(4.6f, 5.2f));
        Entity metro = PlatformTrain(metroType, s_Coach), twoEngines = PlatformTrain(twoEnginesType, s_Coach, twoEnginesType);
        Entity both = PlatformTrain(SingleCar("Both lists"));
        int turnedLines = s_TurnedLines;
        Expect("before the reload: turned", train, PathFlags.Updated, TrainTurner.Turned);
        s_Log.Clear();
        Reverse(car, PathFlags.Updated);
        Check("before the reload: single car left alone", s_Log.Count == 0 && IsBackwards(car), string.Join(" || ", s_Log));

        File.WriteAllText(path, "// comment\n{ \"neverTurn\": [ /* x */ \"Reload test engine\", \"Both lists\", ], \"alwaysTurn\": [ \"Reload test car\", \"Reload test metro\", \"Two engines\", \"Both lists\" ] }");
        TrainTypeExceptions.Mod.Load(path);
        s_Rig.DestroyTrain(car);
        s_Rig.Tracks.Remove(car);
        car = PlatformTrain(carType);
        Expect("after the reload: on the list", train, PathFlags.Updated, "leave: on the list of exceptions");
        Expect("after the reload: single car turned", car, PathFlags.Updated, TrainTurner.Turned);

        Expect("metro on the list: turned", metro, PathFlags.Updated, TrainTurner.Turned, "| metro ");
        Check("name in both lists is reported", string.Join(",", TrainTypeExceptions.Mod.NamesInBothSections()) == "Both lists");
        Step();
        s_Log.Clear();
        Reverse(both, PathFlags.Updated);
        Step();
        Check("name in both lists: not turned", s_Log.Count == 0 && IsBackwards(both), string.Join(" || ", s_Log));

        TrainTypeExceptions.Mod.Load(path);
        s_Log.Clear();
        Step();
        Step();
        Check("entry without effect is noted once", s_Log.Count(l => l.StartsWith("EXCEPTIONS | ")) == 1 && s_Log.Any(l => l.EndsWith("engine at both ends | Two engines")), string.Join(" || ", s_Log));
        int revision = TrainTypeExceptions.Revision;
        foreach (string damaged in new[] { "", "{", "[]", "{ \"neverTurn\": [] }", "{ \"neverTurn\": \"x\", \"alwaysTurn\": [] }", "{ \"neverTurn\": [ 5 ], \"alwaysTurn\": [] }" })
        {
            File.WriteAllText(path, damaged);
            bool refused = false;
            try { TrainTypeExceptions.Mod.Load(path); }
            catch (Exception) { refused = true; }
            Check("damaged file refused, list kept: " + damaged, refused && TrainTypeExceptions.Revision == revision && TrainTypeExceptions.IsNeverTurned("Reload test engine"));
        }
        File.Delete(path);
        TrainTypeExceptions.Mod.Load(ExceptionsPath);
        // These trains are gone before their follow-up lines.
        foreach (Entity gone in new[] { train, car, metro, twoEngines, both })
        {
            s_Rig.DestroyTrain(gone);
            s_Rig.Tracks.Remove(gone);
        }
        s_TurnedLines = turnedLines;
    }

    /// <summary>The player's own list: created empty, never overwritten, and stronger than the mod's list.</summary>
    private static void PlayerExceptionsTest()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ExceptionsPath), "player", "new folder");
        string path = Path.Combine(folder, TrainTypeExceptions.PlayerFileName);
        TrainTypeExceptionList player = TrainTypeExceptions.Player;
        TrainTypeExceptions.CreatePlayerFile(path);
        player.Load(path);
        Check("player's list: created, empty and readable", player.IsLoaded && player.NeverTurnedCount == 0 && player.AlwaysTurnedCount == 0);

        const string never = "Player test engine", modNever = "BR412-GenericEngineCar04-X", modAlways = "komurkaTatraT3SU";
        Entity train = PlatformTrain(s_Rig.Prefab(never, true, TrackTypes.Train, new float2(9.6f, 9.6f), new float2(4.6f, 5.2f)), s_Coach);
        Entity listed = PlatformTrain(s_Rig.Prefab(modNever, true, TrackTypes.Train, new float2(9.6f, 9.6f), new float2(4.6f, 5.2f)), s_Coach);
        Entity car = PlatformTrain(SingleCar(modAlways));
        Expect("empty player's list: the mod's list counts", listed, PathFlags.Updated, "leave: on the list of exceptions");
        int turnedLines = s_TurnedLines;

        string text = "{ \"neverTurn\": [ \"" + never + "\", \"" + modAlways + "\" ], \"alwaysTurn\": [ \"" + modNever + "\" ] }";
        File.WriteAllText(path, text);
        TrainTypeExceptions.CreatePlayerFile(path);
        Check("player's list: an existing file is not touched", File.ReadAllText(path) == text);
        player.Load(path);
        Expect("player: never turn", train, PathFlags.Updated, "leave: on the list of exceptions");
        s_Log.Clear();
        Step();
        Step();
        Check("player: turn a type that the mod never turns", !IsBackwards(listed) && s_Rig.Layout(listed)[0] == listed, string.Join(" || ", s_Log));
        s_Log.Clear();
        Reverse(car, PathFlags.Updated);
        Step();
        Check("player: leave a single car that the mod turns", s_Log.Count == 0 && IsBackwards(car), string.Join(" || ", s_Log));

        File.WriteAllText(path, "{ \"neverTurn\": [ \"a\" \"b\" ], \"alwaysTurn\": [] }");
        bool refused = false;
        try { player.Load(path); }
        catch (Exception) { refused = true; }
        Check("player's list damaged: previous list kept, the mod's list too", refused && TrainTypeExceptions.IsNeverTurned(never) && TrainTypeExceptions.IsLoaded && TrainTypeExceptions.Mod.NeverTurnedCount == 51);

        File.Delete(path);
        TrainTypeExceptions.CreatePlayerFile(path);
        player.Load(path);
        Check("player's list deleted: empty again, the mod's list counts", TrainTypeExceptions.IsNeverTurned(modNever) && TrainTypeExceptions.IsAlwaysTurned(modAlways) && !TrainTypeExceptions.IsNeverTurned(never));
        foreach (Entity gone in new[] { train, listed, car })
        {
            s_Rig.DestroyTrain(gone);
            s_Rig.Tracks.Remove(gone);
        }
        s_TurnedLines = turnedLines;
    }

    /// <summary>The same departure of a single car twice: once turned by the mod, once as the game leaves it.</summary>
    private static void SingleCarDrivesTest(string name, float noseGap, params float[] lanes)
    {
        Entity turned = s_Rig.CreateTrain(true, s_Rig.CreateTrack(true, lanes), noseGap, SingleCar("komurkaTatraT3SU"));
        Entity control = s_Rig.CreateTrain(true, s_Rig.CreateTrack(true, lanes), noseGap, SingleCar("komurkaTatraT3SU"));
        Step();
        s_Log.Clear();
        float3 oldPlace = s_Rig.Position(turned);
        Reverse(turned, PathFlags.Updated);
        string line = string.Join(" || ", s_Log);
        s_Rig.SetDeparturePath(control);
        s_Reverser.Train = control;
        s_Reverser.Update();

        var problems = new List<string>();
        void Require(bool ok, string problem) { if (!ok) problems.Add(problem); }
        Require(line.StartsWith("REVERSED | " + TrainTurner.Turned), line);
        Require(!IsBackwards(turned) && IsBackwards(control), "direction of the car");
        // The nose may not stand beyond the lane of the leading bogie, so the car can shift by its overhang of 4.5 m. Longer trains do the same.
        Require(math.distance(s_Rig.Position(turned), oldPlace) < 4.5f, "moved " + math.distance(s_Rig.Position(turned), oldPlace) + " m while turning");
        Require(s_Rig.LaneObjectProblem(turned, true) == null, "lane objects after the turn");
        float3 start = s_Rig.Position(turned), controlStart = s_Rig.Position(control);
        float track = 0f, controlTrack = 0f;
        string laneProblem = null;
        for (int i = 0; i < 60; i++)
        {
            s_Rig.DriveStep();
            track = math.max(track, s_Rig.WorstTrackError(turned));
            controlTrack = math.max(controlTrack, s_Rig.WorstTrackError(control));
            laneProblem = laneProblem ?? s_Rig.LaneObjectProblem(turned, false);
        }
        float3 way = s_Rig.Position(turned) - start;
        float moved = math.length(way), controlMoved = math.distance(controlStart, s_Rig.Position(control));
        Require(moved > 50f && math.abs(moved - controlMoved) < 3f, "distance " + moved + ", without the mod " + controlMoved);
        Require(math.dot(math.forward(s_Entities.GetComponentData<Transform>(turned).m_Rotation), way) > 0f, "does not drive nose first");
        Require(math.dot(math.forward(s_Entities.GetComponentData<Transform>(control).m_Rotation), s_Rig.Position(control) - controlStart) < 0f, "control does not drive backwards");
        Require(track < math.max(1f, controlTrack + 0.5f), "bogies away from their lanes: " + track);
        Require(laneProblem == null, "lane objects while driving: " + laneProblem);
        Check("single car, turn and drive, " + name, problems.Count == 0, string.Join("\n      ", problems));
        s_Rig.DestroyTrain(turned);
        s_Rig.DestroyTrain(control);
    }

    /// <summary>Switched off: as without the mod. Switched on again: applies from the next departure.</summary>
    private static void ModeTest()
    {
        s_Mode = TrainTurnMode.Off;
        Entity train = PlatformTrain(s_Engine, s_Coach, s_Coach);
        Step();
        s_Log.Clear();
        Reverse(train, PathFlags.Updated);
        for (int i = 0; i < 5; i++)
            Step();
        Check("mode off: not turned, no line", s_Log.Count == 0 && s_Rig.Layout(train)[2] == train);
        s_Mode = TrainTurnMode.AllTrainsAndTrams;
        Step();
        string line = s_Log.SingleOrDefault(l => l.StartsWith("STANDING")) ?? "";
        Check("mode on again: turned before it leaves", line.StartsWith("STANDING | " + TrainTurner.Turned) && s_Rig.Layout(train)[0] == train);
    }

    /// <summary>Engine at the rear without a reversal that the mod saw, as in a city that was saved that way.</summary>
    private static void StandingTrainTest()
    {
        Entity NewTrain()
        {
            Entity created = PlatformTrain(s_Engine, s_Coach, s_Coach);
            s_Rig.SetDeparturePath(created);
            s_Reverser.Train = created;
            // Not through the update order, so the mod does not see it.
            s_Reverser.Update();
            return created;
        }
        bool Turned(Entity train) => s_Rig.Layout(train)[0] == train;

        Entity boarding = NewTrain();
        s_Entities.SetComponentData(boarding, new PublicTransport { m_State = PublicTransportFlags.Boarding });
        Step();
        Check("standing, boarding: left alone", !Turned(boarding));
        s_Entities.SetComponentData(boarding, new PublicTransport());
        s_Entities.SetComponentData(boarding, new PathOwner(PathFlags.Pending));
        Step();
        Check("standing, waits for its route: left alone", !Turned(boarding));
        s_Entities.SetComponentData(boarding, new PathOwner());
        Step();
        Check("standing, ready to leave: turned", Turned(boarding) && s_Rig.LaneObjectProblem(boarding, true) == null);

        Entity noRoute = NewTrain();
        s_Entities.GetBuffer<PathElement>(noRoute).Clear();
        Step();
        Check("standing, no route: left alone", !Turned(noRoute));
        s_Rig.DestroyTrain(noRoute);
        s_Rig.Tracks.Remove(noRoute);

        foreach (TrainLaneFlags flag in new[] { TrainLaneFlags.EndOfPath, TrainLaneFlags.Return })
        {
            Entity atEnd = NewTrain();
            Entity first = s_Rig.Layout(atEnd)[0];
            TrainCurrentLane lane = s_Entities.GetComponentData<TrainCurrentLane>(first);
            lane.m_Front.m_LaneFlags |= flag;
            s_Entities.SetComponentData(first, lane);
            Step();
            Check("standing, " + flag + ": left alone", !Turned(atEnd));
            s_Rig.DestroyTrain(atEnd);
            s_Rig.Tracks.Remove(atEnd);
        }

        // Almost at rest just before a return point or the end of the route: the mark is still on the lane ahead, not on the bogie.
        foreach (TrainLaneFlags flag in new[] { TrainLaneFlags.EndOfPath, TrainLaneFlags.Return })
        foreach (float distance in new[] { 1f, 100f, 400f })
        {
            Entity arriving = NewTrain();
            Entity first = s_Rig.Layout(arriving)[0];
            TrainCurrentLane lane = s_Entities.GetComponentData<TrainCurrentLane>(first);
            lane.m_Front.m_CurvePosition.w = lane.m_Front.m_CurvePosition.y;
            s_Entities.SetComponentData(first, lane);
            s_Entities.GetBuffer<TrainNavigationLane>(arriving).Add(new TrainNavigationLane
            {
                m_Lane = s_Rig.CreateTrack(false, 500f)[0], m_CurvePosition = new float2(0f, distance / 500f), m_Flags = flag,
            });
            SetSpeed(arriving, 0.07f);
            s_Log.Clear();
            Step();
            bool handled = s_Log.Any(l => l.StartsWith("STANDING"));
            // The end of the route only counts when the train is there. Before a near return point it may run backwards.
            bool expected = distance > (flag == TrainLaneFlags.Return ? 300f : 5f);
            Check("standing, " + flag + " " + distance + " m ahead: " + (expected ? "handled" : "left alone"), handled == expected);
            s_Rig.DestroyTrain(arriving);
            s_Rig.Tracks.Remove(arriving);
        }

        // Several return points in a row: the train runs backwards to the near one and is turned only where the way is free.
        foreach (float extra in new[] { 0f, 400f })
        {
            Entity zigzag = PlatformTrain(s_Engine, s_Coach, s_Coach);
            Step();
            s_Rig.SetDeparturePath(zigzag);
            DynamicBuffer<PathElement> path = s_Entities.GetBuffer<PathElement>(zigzag);
            if (extra == 0f)
            {
                PathElement end = path[path.Length - 1];
                end.m_Flags |= PathElementFlags.Return;
                path[path.Length - 1] = end;
            }
            else
            {
                Entity far = s_Rig.CreateTrack(false, extra)[0];
                s_Entities.GetBuffer<PathElement>(zigzag).Add(new PathElement(far, new float2(0f, 1f), PathElementFlags.Return));
            }
            s_Entities.SetComponentData(zigzag, new PathOwner(PathFlags.Updated));
            s_Log.Clear();
            s_Reverser.Train = zigzag;
            Step();
            Check("reversed, next return point " + (extra == 0f ? "near: runs backwards" : "far: turned"), Turned(zigzag) == (extra != 0f)
                && s_Log.Any(l => l.StartsWith(extra == 0f ? "REVERSED | not turned: the game reverses it again in " : "REVERSED | " + TrainTurner.Turned)), string.Join(" || ", s_Log));
            if (extra == 0f)
            {
                for (int i = 0; i < 5; i++)
                    Step();
                Check("waits before a near return point: not turned, no further line", !Turned(zigzag) && s_Log.Count == 1, string.Join(" || ", s_Log));
            }
            else
            {
                s_TurnedLines--;
            }
            s_Rig.DestroyTrain(zigzag);
            s_Rig.Tracks.Remove(zigzag);
        }

        // Turned while standing, then reversed by the game at once: the engine must lead again.
        Entity reversedAgain = PlatformTrain(s_Coach, s_Coach, s_Engine);
        Entity engine = s_Rig.Layout(reversedAgain)[2];
        s_Rig.SetPathAhead(reversedAgain);
        s_Log.Clear();
        Step();
        bool turnedWhileStanding = s_Rig.Layout(reversedAgain)[0] == engine && s_Log.Any(l => l.StartsWith("STANDING | " + TrainTurner.Turned));
        s_Log.Clear();
        Reverse(reversedAgain, PathFlags.Updated);
        Check("turned while standing, then reversed: turned again", turnedWhileStanding && s_Rig.Layout(reversedAgain)[0] == engine
            && s_Log.Any(l => l.StartsWith("REVERSED | " + TrainTurner.Turned)), string.Join(" || ", s_Log));
        s_Log.Clear();
        Reverse(reversedAgain, PathFlags.Updated);
        Check("reversed again right after that: not turned every time", s_Log.Any(l => l.StartsWith("REVERSED | not turned: turned a moment ago")), string.Join(" || ", s_Log));
        s_Rig.DestroyTrain(reversedAgain);
        s_Rig.Tracks.Remove(reversedAgain);
        // Turned twice, gone before the follow-up line.
        s_TurnedLines -= 2;

        Entity moving = NewTrain();
        SetSpeed(moving, 5f);
        Step();
        Check("engine at the rear, moving: left alone", !Turned(moving));
        SetSpeed(moving, 0f);
        Step();
        Check("engine at the rear, next stop: turned", Turned(moving));
        s_Rig.DestroyTrain(moving);
        s_Rig.Tracks.Remove(moving);
        s_Rig.DestroyTrain(boarding);
        s_Rig.Tracks.Remove(boarding);
        // Gone before their follow-up line.
        s_TurnedLines -= 2;
        s_Log.Clear();
    }

    private static void SetSpeed(Entity train, float speed)
    {
        foreach (Entity vehicle in s_Rig.Layout(train))
        {
            TrainNavigation navigation = s_Entities.GetComponentData<TrainNavigation>(vehicle);
            navigation.m_Speed = speed;
            s_Entities.SetComponentData(vehicle, navigation);
        }
    }

    /// <summary>A path that starts elsewhere: the train must stay exactly as the game left it.</summary>
    private static void RefusedTurnTest()
    {
        Entity train = PlatformTrain(s_Engine, s_Coach, s_Coach);
        Step();
        s_Log.Clear();
        s_Entities.SetComponentData(train, new PathOwner(PathFlags.Updated));
        s_Entities.GetBuffer<PathElement>(train).Add(new PathElement(s_Rig.CreateTrack(true, 50f)[0], new float2(1f, 0f)));
        float3 position = s_Rig.Position(train);
        s_Reverser.Train = train;
        Step();
        // Follow-up lines of earlier trains may fall into the same step.
        s_Log.RemoveAll(l => l.StartsWith("AFTER TURN"));
        Check("path goes on far away", s_Log.Count == 1 && s_Log[0].StartsWith("REVERSED | not turned: the path goes on ")
            && s_Log[0].Contains("[ENGINE] " + kEngine + " (backwards)") && s_Rig.Position(train).Equals(position));
        s_Log.Clear();
        for (int i = 0; i < 40; i++)
            Step();
        Check("refused train is not tried again while it stands", !s_Log.Any(l => l.StartsWith("STANDING")) && s_Rig.Position(train).Equals(position));
    }

    /// <summary>The path leaves the first lane right at the old rear bogie, and the old front bogie stands at the very end of the track: no room, so nothing may change.</summary>
    private static void NoRoomTest()
    {
        Entity train = s_Rig.CreateTrain(true, s_Rig.CreateTrack(true, 200f), -5f, s_Engine, s_Coach, s_Coach);
        Step();
        s_Log.Clear();
        s_Rig.SetDeparturePath(train);
        DynamicBuffer<PathElement> path = s_Entities.GetBuffer<PathElement>(train);
        PathElement element = path[0];
        element.m_TargetDelta.y = element.m_TargetDelta.x;
        path[0] = element;
        s_Entities.SetComponentData(train, new PathOwner(PathFlags.Updated));
        float3[] positions = s_Rig.Layout(train).Select(s_Rig.Position).ToArray();
        float trackError = s_Rig.WorstTrackError(train);
        s_Reverser.Train = train;
        Step();
        Check("no room behind the train: refused", s_Log.Count == 1 && s_Log[0].StartsWith("REVERSED | not turned: not enough track at the rear")
            && s_Log[0].Contains("now leading to rear: Coach (backwards) + Coach + [ENGINE] " + kEngine + " (backwards)"));
        Check("no room behind the train: nobody moved", s_Rig.Layout(train).Select(s_Rig.Position).Reverse().SequenceEqual(positions));
        Check("no room behind the train: bogies on the same spot of their lanes", s_Rig.WorstTrackError(train) == trackError, trackError + " became " + s_Rig.WorstTrackError(train));
        Check("no room behind the train: lane objects", s_Rig.LaneObjectProblem(train, false) == null, s_Rig.LaneObjectProblem(train, false));
    }

    /// <summary>The game remembers only one lane between two bogies. With two, the track under the train is unknown, so nothing may change.</summary>
    private static void TwoTinyLanesBetweenBogiesTest()
    {
        foreach (float length in new[] { 88f, 90f, 93f })
        {
            Entity train = s_Rig.CreateTrain(true, s_Rig.CreateTrack(true, 300f, 2f, 2f, length), 3f, s_Engine, s_Coach, s_Coach, s_Coach);
            float3[] positions = s_Rig.Layout(train).Select(s_Rig.Position).ToArray();
            Step();
            s_Log.Clear();
            Reverse(train, PathFlags.Updated);
            Check("two tiny lanes between bogies, rest of " + length + " m: refused, nobody moved",
                s_Log.Count == 1 && s_Log[0].StartsWith("REVERSED | skip: lanes under the train are not connected")
                && s_Rig.Layout(train).Select(s_Rig.Position).Reverse().SequenceEqual(positions));
            s_Rig.DestroyTrain(train);
        }
    }

    /// <summary>The same departure twice: once turned by the mod, once as the game leaves it.</summary>
    private static void TurnAndDriveTest(string name, float noseGap, params float[] lanes)
    {
        TurnAndDriveTest(name, Departure.Straight, 0f, noseGap, lanes);
    }

    private enum Departure
    {
        Straight,
        /// <summary>As Straight, but the route already lies in the list of next lanes.</summary>
        ReturnPoint,
        /// <summary>At a return point behind a switch; the route goes on over another lane.</summary>
        Branch,
    }

    private static void SetRoute(Entity train, Departure departure, float gap)
    {
        if (departure == Departure.Branch)
            s_Rig.SetBranchPath(train, gap);
        else
            s_Rig.SetDeparturePath(train);
    }

    private static void TurnAndDriveTest(string name, Departure departure, float gap, float noseGap, params float[] lanes)
    {
        Entity turned = s_Rig.CreateTrain(true, s_Rig.CreateTrack(true, lanes), noseGap, s_Engine, s_Coach, s_Coach, s_Coach);
        Entity control = s_Rig.CreateTrain(true, s_Rig.CreateTrack(true, lanes), noseGap, s_Engine, s_Coach, s_Coach, s_Coach);
        Entity[] order = s_Rig.Layout(turned);
        Entity engine = order[0], lastCoach = order[3];
        float3 frontEnd = s_Rig.Position(engine), rearEnd = s_Rig.Position(lastCoach);
        Step();
        s_Log.Clear();
        SetRoute(turned, departure, gap);
        s_Entities.SetComponentData(turned, new PathOwner(departure == Departure.Straight ? PathFlags.Updated : 0));
        if (departure != Departure.Straight)
            s_Rig.MoveFirstPathLaneToNavigation(turned);
        s_Reverser.Train = turned;
        Step();
        string line = string.Join(" || ", s_Log);
        // Straight through the game's method, so that the mod does not see it.
        SetRoute(control, departure, gap);
        s_Reverser.Train = control;
        s_Reverser.Update();

        var problems = new List<string>();
        void Require(bool ok, string problem) { if (!ok) problems.Add(problem); }
        Require(line.StartsWith("REVERSED | " + TrainTurner.Turned), line);
        Require(s_Rig.Layout(turned).SequenceEqual(order), "vehicle order");
        Require(math.distance(s_Rig.Position(engine), rearEnd) < 8f, "engine is " + math.distance(s_Rig.Position(engine), rearEnd) + " m from the old rear end");
        Require(math.distance(s_Rig.Position(lastCoach), frontEnd) < 8f, "last coach is " + math.distance(s_Rig.Position(lastCoach), frontEnd) + " m from the old front end");
        Require(s_Rig.LaneObjectProblem(turned, true) == null, "lane objects after the turn: " + s_Rig.LaneObjectProblem(turned, true));
        Require(s_Rig.WorstCouplingError(turned) < 0.3f, "couplings after the turn: " + s_Rig.WorstCouplingError(turned));
        foreach (Entity vehicle in order)
        {
            DynamicBuffer<TransformFrame> frames = s_Entities.GetBuffer<TransformFrame>(vehicle, true);
            for (int i = 0; i < frames.Length; i++)
                Require(frames[i].m_Position.Equals(s_Rig.Position(vehicle)), "stored frame " + i);
        }

        Entity controlFirst = s_Rig.Layout(control)[0];
        float3 start = s_Rig.Position(engine), controlStart = s_Rig.Position(controlFirst);
        float coupling = 0f, controlCoupling = 0f, track = 0f, controlTrack = 0f, jump = 0f;
        string laneProblem = null;
        bool controlPositionsDiffer = false;
        for (int i = 0; i < 60; i++)
        {
            float3 before = s_Rig.Position(engine);
            s_Rig.DriveStep();
            jump = math.max(jump, math.distance(before, s_Rig.Position(engine)) - s_Entities.GetComponentData<TrainNavigation>(engine).m_Speed * (4f / 15f));
            coupling = math.max(coupling, s_Rig.WorstCouplingError(turned));
            controlCoupling = math.max(controlCoupling, s_Rig.WorstCouplingError(control));
            track = math.max(track, s_Rig.WorstTrackError(turned));
            controlTrack = math.max(controlTrack, s_Rig.WorstTrackError(control));
            laneProblem = laneProblem ?? s_Rig.LaneObjectProblem(turned, false);
            controlPositionsDiffer |= s_Rig.LaneObjectProblem(control, true) != null;
        }
        float moved = math.distance(start, s_Rig.Position(engine)), controlMoved = math.distance(controlStart, s_Rig.Position(controlFirst));
        Require(moved > 50f && math.abs(moved - controlMoved) < 12f, "distance");
        Require(math.distance(s_Rig.Position(engine), frontEnd) > math.distance(s_Rig.Position(lastCoach), frontEnd), "engine does not lead");
        Require(coupling < math.max(0.3f, controlCoupling + 0.1f), "couplings while driving");
        Require(track < math.max(1f, controlTrack + 0.5f), "bogies away from their lanes");
        Require(jump < 0.5f, "jump while driving");
        Require(laneProblem == null, "lane objects while driving: " + laneProblem);
        Check("turn and drive, " + name, problems.Count == 0, string.Join("\n      ", problems));
        Console.WriteLine(FormattableString.Invariant($"    drove {moved:F1} m (without the mod {controlMoved:F1}), coupling error {coupling:F2} ({controlCoupling:F2}), track error {track:F2} ({controlTrack:F2}), jump {jump:F2}, rounded lane positions without the mod: {controlPositionsDiffer}"));
        s_Rig.DestroyTrain(turned);
        s_Rig.DestroyTrain(control);
    }

    /// <summary>A train that stands with its engine at the rear, for example at a signal, and goes on in the same direction.</summary>
    private static void StandingTrainDrivesOnTest(string name, float noseGap, params float[] lanes)
    {
        Entity turned = s_Rig.CreateTrain(true, s_Rig.CreateTrack(false, lanes), noseGap, s_Coach, s_Coach, s_Coach, s_Engine);
        Entity control = s_Rig.CreateTrain(true, s_Rig.CreateTrack(false, lanes), noseGap, s_Coach, s_Coach, s_Coach, s_Engine);
        Entity engine = s_Rig.Layout(turned)[3];
        float3 frontEnd = s_Rig.Position(turned);
        s_Rig.SetPathAhead(turned);
        s_Log.Clear();
        // The control train has no route yet, so the mod leaves it alone.
        Step();
        string line = string.Join(" || ", s_Log);
        s_Rig.SetPathAhead(control);

        var problems = new List<string>();
        void Require(bool ok, string problem) { if (!ok) problems.Add(problem); }
        Require(line.StartsWith("STANDING | " + TrainTurner.Turned), line);
        Require(s_Rig.Layout(turned)[0] == engine && s_Rig.Layout(control)[0] == control, "vehicle order");
        Require(math.distance(s_Rig.Position(engine), frontEnd) < 8f, "engine is not at the front end");
        Require(s_Rig.LaneObjectProblem(turned, true) == null, "lane objects after the turn");
        float3 start = s_Rig.Position(engine), controlStart = s_Rig.Position(control);
        float coupling = s_Rig.WorstCouplingError(turned), track = 0f, controlTrack = 0f, jump = 0f;
        string laneProblem = null;
        for (int i = 0; i < 60; i++)
        {
            float3 before = s_Rig.Position(engine);
            s_Rig.DriveStep();
            jump = math.max(jump, math.distance(before, s_Rig.Position(engine)) - s_Entities.GetComponentData<TrainNavigation>(engine).m_Speed * (4f / 15f));
            coupling = math.max(coupling, s_Rig.WorstCouplingError(turned));
            track = math.max(track, s_Rig.WorstTrackError(turned));
            controlTrack = math.max(controlTrack, s_Rig.WorstTrackError(control));
            laneProblem = laneProblem ?? s_Rig.LaneObjectProblem(turned, false);
        }
        float moved = math.distance(start, s_Rig.Position(engine)), controlMoved = math.distance(controlStart, s_Rig.Position(control));
        Require(moved > 50f && math.abs(moved - controlMoved) < 12f, "distance");
        // Tracks are built towards +x, and the route goes on there.
        Require(s_Rig.Position(engine).x - start.x > 50f && s_Rig.Position(engine).x > s_Rig.Position(turned).x, "direction");
        Require(coupling < 0.3f, "couplings: " + coupling);
        Require(track < math.max(1f, controlTrack + 0.5f), "bogies away from their lanes");
        Require(jump < 0.5f, "jump while driving");
        Require(laneProblem == null, "lane objects while driving: " + laneProblem);
        Check("standing train drives on, " + name, problems.Count == 0, string.Join("\n      ", problems));
        Console.WriteLine(FormattableString.Invariant($"    drove {moved:F1} m (without the mod {controlMoved:F1}), coupling error {coupling:F2}, track error {track:F2} ({controlTrack:F2}), jump {jump:F2}"));
        s_Rig.DestroyTrain(turned);
        s_Rig.DestroyTrain(control);
    }

    private static void SummaryAndReadOnlyTest(Entity train)
    {
        s_Log.Clear();
        string before = State(train);
        int updates = s_Reverser.Updates;
        for (int i = 0; i < 1024; i++)
            Step();
        Check("runs once every 16 frames", s_Reverser.Updates - updates == 1024);
        Check("one summary and one cost line", s_Log.Count(l => l.StartsWith("SUMMARY")) == 1 && s_Log.Count(l => l.StartsWith("COST")) == 1);
        Check("one follow-up line for each turned train", s_FollowUpLines == s_TurnedLines && s_Log.Where(l => l.StartsWith("AFTER TURN")).All(l => l.Contains("| 1024 frames later")), s_TurnedLines + " turned, " + s_FollowUpLines + " follow-up lines");
        Check("trains that do not reverse stay unchanged", State(train) == before);
        foreach (string line in s_Log)
            Console.WriteLine("    " + line);
    }

    private static string State(Entity train)
    {
        return string.Join(";", s_Rig.Layout(train).Select(v =>
        {
            TrainCurrentLane lane = s_Entities.GetComponentData<TrainCurrentLane>(v);
            return v + "," + s_Entities.GetComponentData<Train>(v).m_Flags + "," + lane.m_Front.m_Lane + lane.m_Front.m_CurvePosition + lane.m_Rear.m_Lane + lane.m_Rear.m_CurvePosition
                + s_Entities.GetComponentData<TrainNavigation>(v).m_Speed + s_Rig.Position(v);
        })) + s_Entities.GetComponentData<PathOwner>(train).m_State + s_Entities.UniversalQuery.CalculateEntityCount();
    }

    private static void Expect(string name, Entity train, PathFlags path, params string[] parts)
    {
        // One quiet update first, so that only the reversal is left to log.
        Step();
        s_Log.Clear();
        Reverse(train, path);
        string line = s_Log.Count == 1 ? s_Log[0] : "";
        string missing = string.Join(" / ", parts.Where(p => !line.Contains(p)));
        Check(name, line.StartsWith("REVERSED | " + parts[0]) && missing == "", "missing: " + missing + " in: " + string.Join(" || ", s_Log));
    }

    private static void Reverse(Entity train, PathFlags path)
    {
        s_Rig.SetDeparturePath(train);
        s_Entities.SetComponentData(train, new PathOwner(path));
        s_Reverser.Train = train;
        Step();
    }

    /// <summary>16 simulation frames, through the game's own update order.</summary>
    private static void Step()
    {
        for (int i = 0; i < 16; i++)
        {
            SetFrame(++s_Frame);
            s_Update.Update(SystemUpdatePhase.GameSimulation, s_Frame, 0);
        }
    }

    private static void SetFrame(uint frame)
    {
        typeof(SimulationSystem).GetProperty("frameIndex").SetValue(s_Entities.World.GetExistingSystemManaged<SimulationSystem>(), frame);
    }

    /// <summary>One passenger who is seated and one who is leaving.</summary>
    private static void AddPassengers(Entity train, int vehicleIndex)
    {
        Entity vehicle = s_Rig.Layout(train)[vehicleIndex];
        foreach (CreatureVehicleFlags flags in new[] { CreatureVehicleFlags.Ready, CreatureVehicleFlags.Exiting })
        {
            Entity passenger = s_Entities.CreateEntity();
            s_Entities.AddComponentData(passenger, new CurrentVehicle(vehicle, flags));
            s_Entities.GetBuffer<Passenger>(vehicle).Add(new Passenger(passenger));
        }
    }

    private static void Check(string name, bool ok, string details = "")
    {
        if (!ok)
            s_Failures++;
        Console.WriteLine((ok ? "TEST PASS " : "TEST FAIL ") + name + (ok ? "" : ": " + (details == "" ? string.Join(" || ", s_Log) : details)));
    }
}
