using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;

// Plain .NET versions of the few engine calls that Unity.Entities needs. Name = Type_Method.
public static unsafe class EngineStubs
{
    static readonly Dictionary<string, IntPtr> s_Shared = new Dictionary<string, IntPtr>();
    static readonly IntPtr s_SystemId = Marshal.AllocHGlobal(64);

    public static void* UnsafeUtility_MallocTracked(long size, int alignment, int allocator, int skip) => UnsafeUtility_Malloc(size, alignment, allocator);
    public static void* UnsafeUtility_Malloc(long size, int alignment, int allocator)
    {
        long align = Math.Max(alignment, 16);
        byte* raw = (byte*)Marshal.AllocHGlobal((IntPtr)(size + align + 8));
        byte* p = (byte*)(((long)raw + 8 + align - 1) / align * align);
        ((byte**)p)[-1] = raw;
        return p;
    }
    public static void UnsafeUtility_FreeTracked(void* p, int allocator) => UnsafeUtility_Free(p, allocator);
    public static void UnsafeUtility_Free(void* p, int allocator) { if (p != null) Marshal.FreeHGlobal((IntPtr)((byte**)p)[-1]); }
    public static void UnsafeUtility_MemCpy(void* d, void* s, long n) => Buffer.MemoryCopy(s, d, n, n);
    public static void UnsafeUtility_MemMove(void* d, void* s, long n) => Buffer.MemoryCopy(s, d, n, n);
    public static void UnsafeUtility_MemCpyReplicate(void* d, void* s, int size, int count)
    { for (int i = 0; i < count; i++) Buffer.MemoryCopy(s, (byte*)d + (long)i * size, size, size); }
    public static void UnsafeUtility_MemCpyStride(void* d, int ds, void* s, int ss, int size, int count)
    { for (int i = 0; i < count; i++) Buffer.MemoryCopy((byte*)s + (long)i * ss, (byte*)d + (long)i * ds, size, size); }
    public static void UnsafeUtility_MemSet(void* d, byte v, long n) { for (long i = 0; i < n; i++) ((byte*)d)[i] = v; }
    public static int UnsafeUtility_MemCmp(void* a, void* b, long n)
    { for (long i = 0; i < n; i++) if (((byte*)a)[i] != ((byte*)b)[i]) return ((byte*)a)[i] - ((byte*)b)[i]; return 0; }
    public static int UnsafeUtility_GetLeakDetectionMode() => 1;
    public static void UnsafeUtility_SetLeakDetectionMode(int v) { }
    public static int UnsafeUtility_LeakRecord(IntPtr h, int c, int s) => 0;
    public static int UnsafeUtility_LeakErase(IntPtr h, int c) => 0;
    public static int UnsafeUtility_CheckForLeaks() => 0;
    public static int UnsafeUtility_ForgiveLeaks() => 0;
    public static void UnsafeUtility_LogError(string m, string f, int l) => Console.WriteLine("engine error: " + m);

    public static int UnsafeUtility_SizeOf(Type type)
    {
        var dm = new DynamicMethod("size", typeof(int), Type.EmptyTypes, typeof(EngineStubs).Module, true);
        var il = dm.GetILGenerator();
        il.Emit(OpCodes.Sizeof, type);
        il.Emit(OpCodes.Ret);
        return (int)dm.Invoke(null, null);
    }
    public static int UnsafeUtility_GetFieldOffsetInStruct(FieldInfo field)
    {
        var dm = new DynamicMethod("offset", typeof(int), Type.EmptyTypes, typeof(EngineStubs).Module, true);
        var il = dm.GetILGenerator();
        il.DeclareLocal(field.DeclaringType);
        il.Emit(OpCodes.Ldloca_S, (byte)0);
        il.Emit(OpCodes.Ldflda, field);
        il.Emit(OpCodes.Conv_U);
        il.Emit(OpCodes.Ldloca_S, (byte)0);
        il.Emit(OpCodes.Conv_U);
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Conv_I4);
        il.Emit(OpCodes.Ret);
        return (int)dm.Invoke(null, null);
    }
    public static int UnsafeUtility_GetFieldOffsetInClass(FieldInfo field) => 0;

    static bool Plain(Type t)
    {
        if (t.IsPointer || t.IsPrimitive || t.IsEnum) return true;
        if (!t.IsValueType) return false;
        foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)) if (!Plain(f.FieldType)) return false;
        return true;
    }
    public static bool UnsafeUtility_IsBlittable(Type t) => Plain(t);
    public static bool UnsafeUtility_IsUnmanaged(Type t) => Plain(t);
    public static bool UnsafeUtility_IsValidNativeContainerElementType(Type t) => Plain(t);
    public static int UnsafeUtility_GetScriptingTypeFlags(Type t) => Plain(t) ? 3 : 0;
    public static void* UnsafeUtility_PinSystemArrayAndGetAddress(object target, ulong* handle) => Pin(target, handle);
    public static void* UnsafeUtility_PinSystemObjectAndGetAddress(object target, ulong* handle) => Pin(target, handle);
    static void* Pin(object target, ulong* handle)
    { var h = GCHandle.Alloc(target, GCHandleType.Pinned); *handle = (ulong)(long)GCHandle.ToIntPtr(h); return (void*)h.AddrOfPinnedObject(); }
    public static void UnsafeUtility_ReleaseGCObject(ulong handle) => GCHandle.FromIntPtr((IntPtr)(long)handle).Free();

    public static void* BurstCompilerService_GetOrCreateSharedMemory(byte* key, uint size, uint alignment)
    {
        string k = ((ulong*)key)[0] + "-" + ((ulong*)key)[1];
        if (!s_Shared.TryGetValue(k, out IntPtr p))
        {
            p = (IntPtr)UnsafeUtility_Malloc(size, (int)alignment, 4);
            UnsafeUtility_MemSet((void*)p, 0, size);
            s_Shared.Add(k, p);
        }
        return (void*)p;
    }
    public static bool BurstCompilerService_get_IsInitialized() => false;
    public static uint BurstCompilerService_GetCurrentExecutionMode() => 0;
    public static void BurstCompilerService_SetCurrentExecutionMode(uint v) { }

    // "Compiled" functions are the managed originals; delegates are kept alive here.
    static readonly List<Delegate> s_Functions = new List<Delegate>();
    public static int BurstCompilerService_CompileAsyncDelegateMethod(object method, string options) { if (!(method is Delegate d)) return 0; s_Functions.Add(d); return s_Functions.Count; }
    public static void* BurstCompilerService_GetAsyncCompiledAsyncDelegateMethod(int id) => id == 0 ? null : (void*)Marshal.GetFunctionPointerForDelegate(s_Functions[id - 1]);
    public static string BurstCompilerService_GetMethodSignature(MethodInfo m) => m.ToString();
    public static void JobsUtility_set_JobCompilerEnabled(bool v) { }
    public static void JobsUtility_set_JobDebuggerEnabled(bool v) { }
    public static bool JobsUtility_GetJobBatchingEnabled() => false;
    public static int JobsUtility_get_ThreadIndex() => 0;
    public static int JobsUtility_get_ThreadIndexCount() => 4;
    public static int JobsUtility_get_JobWorkerMaximumCount() => 3;
    public static int JobsUtility_GetJobQueueWorkerThreadCount() => 3;
    public static bool JobsUtility_get_IsExecutingJob() => false;
    public static bool JobsUtility_get_JobDebuggerEnabled() => false;
    public static bool JobsUtility_get_JobCompilerEnabled() => false;
    public static IntPtr JobsUtility_GetSystemIdCellPtr() => s_SystemId;
    public static void JobsUtility_ClearSystemIds() { }
    public static IntPtr JobsUtility_CreateJobReflectionData(Type a, Type b, object c, object d, object e) => (IntPtr)1;
    public static void JobHandle_ScheduleBatchedJobs() { }
    public static void JobHandle_ScheduleBatchedJobsAndComplete(void* job) { }
    public static void JobHandle_ScheduleBatchedJobsAndCompleteAll(void* jobs, int count) { }
    public static bool JobHandle_ScheduleBatchedJobsAndIsCompleted(void* job) => true;
    public static void JobHandle_CombineDependenciesInternal2_Injected(void* a, void* b, void* r) { }
    public static void JobHandle_CombineDependenciesInternal3_Injected(void* a, void* b, void* c, void* r) { }
    public static void JobHandle_CombineDependenciesInternalPtr_Injected(void* a, int n, void* r) { }

    public static ushort ProfilerUnsafeUtility_CreateCategory(string n, ushort c) => 1;
    public static ushort ProfilerUnsafeUtility_CreateCategory__Unmanaged(byte* n, int l, ushort c) => 1;
    public static IntPtr ProfilerUnsafeUtility_CreateMarker(string n, ushort c, ushort f, int m) => (IntPtr)1;
    public static IntPtr ProfilerUnsafeUtility_CreateMarker__Unmanaged(byte* n, int l, ushort c, ushort f, int m) => (IntPtr)1;
    public static void ProfilerUnsafeUtility_SetMarkerMetadata(IntPtr p, int i, string n, byte t, byte u) { }
    public static void ProfilerUnsafeUtility_SetMarkerMetadata__Unmanaged(IntPtr p, int i, byte* n, int l, byte t, byte u) { }
    public static void ProfilerUnsafeUtility_BeginSample(IntPtr p) { }
    public static void ProfilerUnsafeUtility_BeginSampleWithMetadata(IntPtr p, int c, void* m) { }
    public static void ProfilerUnsafeUtility_EndSample(IntPtr p) { }
    // Scratch folder next to the test, never the real game data folder.
    static string Data(string n) { string d = System.IO.Path.Combine(AppContext.BaseDirectory, "fake-game-data", n); System.IO.Directory.CreateDirectory(d); return d; }
    public static string Application_get_persistentDataPath() => Data("persistent");
    public static string Application_get_dataPath() => Data("data");
    public static string Application_get_streamingAssetsPath() => Data("streaming");
    public static string Application_get_temporaryCachePath() => Data("cache");
    public static string Application_get_consoleLogPath() => System.IO.Path.Combine(Data("persistent"), "Player.log");
    public static string Application_get_version() => "test";
    public static string Application_get_unityVersion() => "2022.3.62f2";
    public static string Application_get_productName() => "test";
    public static string Application_get_companyName() => "test";
    public static int Application_get_platform() => 2;
    public static bool Application_get_isPlaying() => true;
    public static bool Application_get_isBatchMode() => true;
    public static bool Application_get_isFocused() => true;
    public static int Application_GetStackTraceLogType(int t) => 0;
    public static void Application_SetStackTraceLogType(int t, int s) { }
    public static void Application_SetLogCallbackDefined(bool d) { }
    public static int Time_get_frameCount() => 1;
    public static float Time_get_unscaledTime() => 0;
    public static float Time_get_realtimeSinceStartup() => 0;
    public static bool Debug_get_isDebugBuild() => false;
    public static void DebugLogHandler_Internal_Log(int level, int options, string msg, object obj) => Console.WriteLine("engine log: " + msg);
    public static void DebugLogHandler_Internal_LogException(Exception ex, object obj) => Console.WriteLine("engine exception: " + ex);
}
