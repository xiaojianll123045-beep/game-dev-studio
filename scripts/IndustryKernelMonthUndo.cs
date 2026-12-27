using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Expression = System.Linq.Expressions.Expression;

internal interface IIndustryMonthUndoRoots
{
    object Owner { get; }
    void Capture(IndustryKernelMonthUndo journal);
}

// The month owns the model on the scene thread. Capture fields and array contents in typed
// buffers. Restore the existing objects so UI commands and domain references keep their identity.
internal sealed partial class IndustryKernelMonthUndo
{
    private delegate void Capture(IndustryKernelMonthUndo journal, object target);
    private sealed record UndoBoundary(Assembly Models, Type Control = null, Type NativeObject = null, Type Random = null,
        Type Opening = null, Type CampusLayouts = null, Type Campaign = null, Type CampusAwards = null,
        Action<IndustryKernelMonthUndo, int, object> CaptureRandom = null, Func<Type, bool> Exclude = null,
        Func<Type, bool> FrozenPayload = null);
    private static readonly ConditionalWeakTable<object, IndustryKernelMonthUndo> workspaces = new();
    private static readonly Dictionary<Type, Capture> visitors = new();
    // Each planner owns its reflection caches; no scene-thread lock or wait.
    private sealed class Planner
    {
        internal readonly Dictionary<Type, bool> MutableTypes = new(), ReferenceContent = new();
        internal readonly Dictionary<Type, FieldInfo[]> FieldPlans = new();
        internal readonly Dictionary<Type, MethodInfo> LeafVectors = new(), TypedVisits = new();
    }
    private static readonly Planner scenePlanner = new();
    [ThreadStatic] private static Planner workerPlanner;
    private static Planner CurrentPlanner => workerPlanner ?? scenePlanner;
    private sealed record PreparedVisitor(Capture Capture);
    private static readonly ConcurrentDictionary<Type, PreparedVisitor> preparedVisitors = new();
    private static int warmingStarted, warmingStopped;

    private static int AllocatePage() => Interlocked.Increment(ref nextPage) - 1;

    private static void StartWarmVisitors(Type[] roots)
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("DSH_MONTH_UNDO_WARM") == "0") return;
#endif
        if (Interlocked.Exchange(ref warmingStarted, 1) != 0) return;
        // The thread captures only a fixed list of Types, never a career or a scene node.
        try
        {
            new Thread(() => WarmVisitors(roots)) { IsBackground = true, Priority = ThreadPriority.BelowNormal,
                Name = "Industry undo metadata" }.Start();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"[MonthUndo] Metadata warmup unavailable: {error.GetType().Name}");
        }
    }

    private static void WarmVisitors(Type[] roots)
    {
        workerPlanner = new();
        try
        {
            var queue = new Queue<Type>(roots);
            var seenTypes = new HashSet<Type>();
            long start = Stopwatch.GetTimestamp();
            while (queue.TryDequeue(out var type) && seenTypes.Count < 128 &&
                   Volatile.Read(ref warmingStopped) == 0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 450)
            {
#if DEBUG
                if (MonthTiming.UseBaseline)
                {
                    if (!seenTypes.Add(type) || !Traversable(type)) continue;
                }
                else
#endif
                if (!Traversable(type) || !seenTypes.Add(type)) continue;
                // Nullable/tuple internals can contain typed edges, but their boxed values
                // are not useful as independent hot roots. Compile only runtime classes/vectors.
                if (!type.IsValueType && !type.IsInterface && !type.IsAbstract && type != Boundary.Random &&
                    type != Boundary.Opening && type != Boundary.CampusLayouts)
                {
                    var capture = MakeVisitor(type);
                    if (Volatile.Read(ref warmingStopped) != 0) break;
                    preparedVisitors.TryAdd(type, new(capture));
                }
                if (type.IsArray) queue.Enqueue(type.GetElementType());
                else foreach (var field in Fields(type)) queue.Enqueue(field.FieldType);
            }
        }
        catch (Exception error)
        {
            // Warming is opportunistic; unprepared types still use the ordinary visitor.
            Trace.TraceWarning($"[MonthUndo] Metadata warmup stopped: {error.GetType().Name}");
        }
        finally { workerPlanner = null; }
    }
    private static int nextPage;
    private readonly HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
    private int priorObjectCount;
    private Page[] pages = Array.Empty<Page>();
    private IndustryKernelMonthUndo nested;
    private bool active;

    internal static IndustryKernelMonthUndo Begin<TRoots>(TRoots roots) where TRoots : struct, IIndustryMonthUndoRoots
    {
        var journal = workspaces.GetValue(roots.Owner, static _ => new());
        // A hook can start another action while the outer checkpoint still owns its buffers.
        while (journal.active) journal = journal.nested ??= new IndustryKernelMonthUndo();
        journal.active = true;
#if DEBUG
        journal.StartCaptureSample();
#endif
        try {
            if (journal.priorObjectCount > 0) journal.seen.EnsureCapacity(journal.priorObjectCount);
            roots.Capture(journal);
#if DEBUG
            journal.EndCaptureSample();
#endif
            return journal;
        }
        catch { journal.Release(); throw; }
    }

    internal void Restore()
    {
        // Each slot writes captured fields or array cells directly, without invoking model setters.
        // Distinct slots have disjoint destinations, so references can be restored in any page order.
        foreach (var page in pages) page?.Restore();
    }

    internal void Release()
    {
#if DEBUG
        var cleanup = UndoSample.Now();
        int objects = seen.Count;
#endif
        // Large campaigns should not retain a second world of backup rows between turns.
        bool large = seen.Count >= 250_000;
        priorObjectCount = large ? Math.Min(seen.Count, 4_000_000) : 0;
        if (large) pages = Array.Empty<Page>();
        else foreach (var page in pages) page?.Clear();
        seen.Clear();
        if (large) seen.TrimExcess();
        active = false;
#if DEBUG
        var enqueue = UndoSample.Now();
#endif
        StartCompilingAccessors();
#if DEBUG
        if (UndoSample.Enabled)
            ReportUndoSample(enqueue - cleanup, UndoSample.Now() - enqueue, objects);
#endif
    }

#if DEBUG
    private readonly record struct UndoSample(long Ticks, long Bytes)
    {
        internal static readonly bool Enabled = Environment.GetEnvironmentVariable("DSH_MONTH_UNDO_PROFILE") == "1";
        internal static UndoSample Now() => Enabled ? new(Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread()) : default;
        public static UndoSample operator -(UndoSample a, UndoSample b) => new(a.Ticks - b.Ticks, a.Bytes - b.Bytes);
        public static UndoSample operator +(UndoSample a, UndoSample b) => new(a.Ticks + b.Ticks, a.Bytes + b.Bytes);
        internal double Milliseconds => Ticks * 1000.0 / Stopwatch.Frequency;
    }

    // The scene probe buffers these lines until all measured frames are complete.
    internal static Action<string> DiagnosticOutput;
    private static void WriteDiagnostic(string line)
    {
        if (DiagnosticOutput is { } sink) sink(line);
        else Console.WriteLine(line);
    }

    private static UndoSample visitorPreparation, interpreterPreparation;
    private static int visitorMisses, visitorWarmHits, interpreterPlans, undoSampleNumber;
    private static List<(Type Type, UndoSample Cost)> expensiveVisitors;
    private UndoSample captureStart, captureStartVisitors, captureStartInterpreter, captureCost, captureVisitors, captureInterpreter;
    private int captureStartMisses, captureStartWarmHits, captureStartPlans, captureMisses, captureWarmHits, capturePlans;

    private void StartCaptureSample()
    {
        if (!UndoSample.Enabled) return;
        captureCost = captureVisitors = captureInterpreter = default;
        captureMisses = captureWarmHits = capturePlans = 0;
        captureStartVisitors = visitorPreparation;
        captureStartInterpreter = interpreterPreparation;
        captureStartMisses = visitorMisses;
        captureStartWarmHits = visitorWarmHits;
        captureStartPlans = interpreterPlans;
        captureStart = UndoSample.Now();
    }

    private void EndCaptureSample()
    {
        if (!UndoSample.Enabled) return;
        captureCost = UndoSample.Now() - captureStart;
        captureVisitors = visitorPreparation - captureStartVisitors;
        captureInterpreter = interpreterPreparation - captureStartInterpreter;
        captureMisses = visitorMisses - captureStartMisses;
        captureWarmHits = visitorWarmHits - captureStartWarmHits;
        capturePlans = interpreterPlans - captureStartPlans;
    }

    private void ReportUndoSample(UndoSample cleanup, UndoSample enqueue, int objects)
    {
        var execution = captureCost - captureVisitors;
        // One line per snapshot, after all measured work, to keep I/O out of the buckets.
        WriteDiagnostic(FormattableString.Invariant($"MONTH_UNDO n={++undoSampleNumber} objects={objects} total_ms={captureCost.Milliseconds:F3} total_b={captureCost.Bytes} prepare_ms={captureVisitors.Milliseconds:F3} prepare_b={captureVisitors.Bytes} types={captureMisses} warm_hits={captureWarmHits} interpreter_ms={captureInterpreter.Milliseconds:F3} interpreter_b={captureInterpreter.Bytes} plans={capturePlans} execute_ms={execution.Milliseconds:F3} execute_b={execution.Bytes} clear_ms={cleanup.Milliseconds:F3} clear_b={cleanup.Bytes} enqueue_ms={enqueue.Milliseconds:F3} enqueue_b={enqueue.Bytes}"));
        if (expensiveVisitors == null || expensiveVisitors.Count == 0) return;
        WriteDiagnostic("MONTH_UNDO_HOT " + string.Join(" | ", expensiveVisitors.OrderByDescending(row => row.Cost.Ticks).Take(8)
            .Select(row => FormattableString.Invariant($"{row.Type}={row.Cost.Milliseconds:F3}ms/{row.Cost.Bytes}B"))));
        expensiveVisitors.Clear();
    }
#endif

    // Interpreted delegates can capture or restore immediately without emitting IL on
    // the scene thread. Only expression metadata (never a journal, page or model)
    // goes to the worker. Publishing a faster equivalent delegate needs no wait.
    private sealed class Accessor<T>(Expression<T> code, bool coldRestore) where T : Delegate
    {
        // Packed-field restore is only invoked on failure; do not build an interpreter
        // for the success path. A fault before promotion can still restore immediately.
        private T implementation = workerPlanner != null ? code.Compile() : coldRestore ? null : code.Compile(preferInterpretation: true);
        private int remaining = workerPlanner == null && !coldRestore ? 64 : 0;
        private int promoted;
        internal T Current
        {
            get
            {
                if (remaining > 0 && --remaining == 0)
                {
                    compileQueue.Enqueue(Promote);
                    StartAccessorWorker();
                }
                var ready = Volatile.Read(ref implementation);
                if (ready != null) return ready;
                var fallback = code.Compile(preferInterpretation: true);
                return Interlocked.CompareExchange(ref implementation, fallback, null) ?? fallback;
            }
        }
        internal void Promote()
        {
            if (Interlocked.Exchange(ref promoted, 1) == 0) Volatile.Write(ref implementation, code.Compile());
        }
    }

    private static readonly ConcurrentQueue<Action> compileQueue = new();
    private static List<Action> pendingCompilation; // scene thread only
    private static int compilingAccessors;

    private static Accessor<T> PrepareAccessor<T>(Expression<T> code, bool coldRestore = false) where T : Delegate
    {
#if DEBUG
        var start = UndoSample.Now();
#endif
        var accessor = new Accessor<T>(code, coldRestore);
#if DEBUG
        if (UndoSample.Enabled && !coldRestore && workerPlanner == null)
        {
            interpreterPreparation += UndoSample.Now() - start;
            interpreterPlans++;
        }
#endif
        if (workerPlanner == null) (pendingCompilation ??= new()).Add(accessor.Promote);
        return accessor;
    }

    private static void StartCompilingAccessors()
    {
        if (pendingCompilation == null) return;
        foreach (var promote in pendingCompilation) compileQueue.Enqueue(promote);
        pendingCompilation = null;
        StartAccessorWorker();
    }

    private static void StartAccessorWorker()
    {
        if (Interlocked.CompareExchange(ref compilingAccessors, 1, 0) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(static _ => CompileAccessors(), (object)null, preferLocal: false);
    }

    private static void CompileAccessors()
    {
        try
        {
            while (compileQueue.TryDequeue(out var promote))
            {
                try { promote(); }
                catch (Exception error)
                {
                    // A compiled equivalent is optional. Keep the working interpreter.
                    Trace.TraceWarning($"[MonthUndo] Accessor optimization failed: {error.GetType().Name}");
                }
            }
        }
        finally
        {
            Volatile.Write(ref compilingAccessors, 0);
            // A producer could have published work after the worker saw an empty queue.
            if (!compileQueue.IsEmpty) StartAccessorWorker();
        }
    }

    private static Action<T, U> PrepareAction<T, U>(Expression<Action<T, U>> code, bool coldRestore = false)
    {
        var accessor = PrepareAccessor(code, coldRestore);
        return (target, value) => accessor.Current(target, value);
    }

    private abstract class Page
    {
        internal abstract void Restore();
        internal abstract void Clear();
    }

    private sealed class FieldsPage<T, TState>(Action<T,TState> apply) : Page
    {
        private static readonly int MaxRows = Math.Max(4, 65536 / Unsafe.SizeOf<(T,TState)>());
        private readonly List<(T Target,TState Before)[]> full = new();
        private (T Target,TState Before)[] tail = Array.Empty<(T,TState)>();
        private int used;
        internal void Add(T target, TState before)
        {
            if (used == tail.Length)
            {
                var next = new (T,TState)[Math.Min(MaxRows, Math.Max(4, used * 2))];
                if (used != 0) full.Add(tail);
                tail = next;
                used = 0;
            }
            tail[used++] = (target, before);
        }
        internal override void Restore()
        {
            foreach (var block in full)
                foreach (var row in block) apply(row.Target, row.Before);
            for (int i = 0; i < used; i++) apply(tail[i].Target, tail[i].Before);
        }
        internal override void Clear()
        {
            full.Clear();
            if (RuntimeHelpers.IsReferenceOrContainsReferences<(T,TState)>()) Array.Clear(tail, 0, used);
            used = 0;
        }
    }

    // Plain managed models need no native handles or constructors. Reuse one shallow field
    // image per live row, and clear every stored reference when the transaction releases it.
    private sealed class ObjectsPage(Type type, Action<object,object> copy, Action<object> clear) : Page
    {
        private readonly List<object> targets = new();
        private readonly List<object> backups = new();
        internal void Add(object target)
        {
            int row = targets.Count;
            if (row == backups.Count) backups.Add(RuntimeHelpers.GetUninitializedObject(type));
            targets.Add(target);
            copy(target,backups[row]);
        }
        internal override void Restore()
        {
            for (int i=0; i<targets.Count; ++i) copy(backups[i],targets[i]);
        }
        internal override void Clear()
        {
            if (clear != null) for (int i=0; i<targets.Count; ++i) clear(backups[i]);
            targets.Clear();
        }
    }

    private void SaveObject(int index, object target, Func<Page> create)
    {
        GrowPages(index);
        ((ObjectsPage)(pages[index] ??= create())).Add(target);
    }

    // Pack the backing arrays by element type. Copying the full original capacity also covers
    // dictionary free lists, mid-month growth, and commands that hold the original buffer.
    private sealed class ArraysPage<T> : Page
    {
        private readonly List<(T[] Target, T[] Block, int Start)> arrays = new();
        private static readonly int Limit = Math.Max(16, 65536 / Unsafe.SizeOf<T>());
        private T[] block = Array.Empty<T>();
        private int used;
        internal void Add(T[] array)
        {
            if (array.Length == 0) return;
            if (array.Length >= Limit) {
                arrays.Add((array, (T[])array.Clone(), 0));
                return;
            }
            if (array.Length > block.Length - used) {
                int size = Math.Max(array.Length, Math.Min(Limit, Math.Max(16, block.Length * 2)));
                block = new T[size];
                used = 0;
            }
            array.AsSpan().CopyTo(block.AsSpan(used));
            arrays.Add((array, block, used));
            used += array.Length;
        }
        internal override void Restore()
        {
            foreach (var (target, source, start) in arrays)
                source.AsSpan(start, target.Length).CopyTo(target);
        }
        internal override void Clear()
        {
            arrays.Clear();
            block = Array.Empty<T>();
            used = 0;
        }
    }

    private void GrowPages(int index)
    {
        if (index >= pages.Length) Array.Resize(ref pages, Math.Max(index + 1, pages.Length * 2));
    }

    public void Save<T,TState>(int index, T target, TState before, Action<T,TState> apply)
    {
        GrowPages(index);
        var page = (FieldsPage<T,TState>)(pages[index] ??= new FieldsPage<T,TState>(apply));
        page.Add(target, before);
    }

    public void Visit(object target)
    {
        if (target == null) return;
        VisitRuntimeType(target, target.GetType());
    }

    private void VisitRuntimeType(object target, Type type)
    {
        var capture = Visitor(type);
        if (capture != null && seen.Add(target)) capture(this,target);
    }

    private static Capture Visitor(Type type)
    {
        if (!visitors.TryGetValue(type, out var visitor))
        {
#if DEBUG
            var start = UndoSample.Now();
#endif
            bool warmed = preparedVisitors.TryGetValue(type, out var prepared);
            visitors[type] = visitor = warmed ? prepared.Capture : MakeVisitor(type);
#if DEBUG
            if (UndoSample.Enabled)
            {
                var cost = UndoSample.Now() - start;
                visitorPreparation += cost;
                visitorMisses++;
                if (warmed) visitorWarmHits++;
                if (cost.Milliseconds >= 1) (expensiveVisitors ??= new()).Add((type, cost));
            }
#endif
        }
        return visitor;
    }

    private static class Known<T> { internal static readonly Capture Visitor = IndustryKernelMonthUndo.Visitor(typeof(T)); }

    // Arrays are sealed in metadata but remain covariant at runtime.
    private static class ExactType<T> { internal static readonly bool Value = typeof(T).IsSealed && !typeof(T).IsArray; }

    public void VisitTyped<T>(T value) where T : class
    {
        if (value == null) return;
        if (!ExactType<T>.Value) {
            var type = value.GetType();
            if (type != typeof(T)) { VisitRuntimeType(value, type); return; }
        }
        var capture = Known<T>.Visitor;
        if (capture != null && seen.Add(value)) capture(this,value);
    }

    // A frozen payload is still saved as a reference in writable owner fields. Only its contents are skipped.
    private static bool Traversable(Type t) => t != typeof(string) && !t.IsPrimitive && !t.IsEnum &&
        !typeof(Delegate).IsAssignableFrom(t) && Boundary.Control?.IsAssignableFrom(t) != true &&
        Boundary.Exclude?.Invoke(t) != true && Boundary.FrozenPayload?.Invoke(t) != true &&
        (t.IsArray || t.Assembly == Boundary.Models || t.Namespace == "System.Collections.Generic" ||
         t == Boundary.Random || t == typeof(object) || t.IsInterface || t.FullName?.StartsWith("System.ValueTuple`",StringComparison.Ordinal) == true);

    // Field filters and their order are fixed for the process. Cache the same plan
    // for mutability analysis, readonly-edge analysis and visitor generation.
    private static FieldInfo[] Fields(Type type)
    {
        var fieldPlans = CurrentPlanner.FieldPlans;
        if (!fieldPlans.TryGetValue(type, out var fields))
            fieldPlans[type] = fields = ReadFields(type).ToArray();
        return fields;
    }

    private static IEnumerable<FieldInfo> ReadFields(Type t)
    {
        for (; t != null && Traversable(t) && t != typeof(object); t = t.BaseType)
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (Boundary.Exclude?.Invoke(f.FieldType) != true && (f.DeclaringType != Boundary.Campaign ||
                    (f.FieldType != Boundary.CampusLayouts && f.FieldType != Boundary.CampusAwards))) yield return f;
    }

    // A value is already saved in its enclosing field or array. Only nested mutable references
    // require a second visit. An open reference type can still point to a mutable subtype.
    private static bool CanReachMutable(Type t)
    {
        if (!Traversable(t)) return false;
        if (t.IsArray || t == Boundary.Random || !t.IsSealed && !t.IsValueType) return true;
        var mutableTypes = CurrentPlanner.MutableTypes;
        if (mutableTypes.TryGetValue(t,out bool result)) return result;
        mutableTypes[t] = true; // Be conservative on recursive reference graphs.
        return mutableTypes[t] = Fields(t).Any(f => !t.IsValueType && !f.IsInitOnly || CanReachMutable(f.FieldType));
    }

    // A sealed object with only readonly fields and one traversable edge has no state of
    // its own to restore. Follow that edge directly (e.g. receipt -> audit -> factors).
    // Stop inlining at a fixed depth; the ordinary visitor still breaks graph cycles.
    private static FieldInfo ReadOnlyLink(Type type)
    {
        if (!type.IsSealed || type.IsValueType || type.IsArray || !Traversable(type) ||
            Boundary.NativeObject?.IsAssignableFrom(type) == true) return null;
        FieldInfo link = null;
        foreach (var field in Fields(type)) {
            if (!field.IsInitOnly) return null;
            if (!CanReachMutable(field.FieldType)) continue;
            if (link != null) return null;
            link = field;
        }
        return link;
    }

    private static IEnumerable<Expression> VisitReferences(ParameterExpression journal, Expression value, int depth = 0)
    {
        // Campus month writes replace the layout dictionary. Capture its root in the owner backup,
        // but never walk per-piece cosmetic data when taking a monthly checkpoint.
        if (value.Type == Boundary.Opening || value.Type == Boundary.CampusLayouts || !CanReachMutable(value.Type)) yield break;
        if (value.Type.IsSZArray) {
            var element = value.Type.GetElementType();
            if ((element.IsValueType || element.IsSealed && !element.IsArray) && !CanReachMutable(element)) {
                yield return Expression.Call(journal, ClosedMethod(visitLeafVectorMethod, CurrentPlanner.LeafVectors, element), value);
                yield break;
            }
        }
        if (depth < 2 && ReadOnlyLink(value.Type) is {} link) {
            var owner = Expression.Variable(value.Type);
            var child = VisitReferences(journal,Expression.Field(owner,link),depth + 1).ToArray();
            if (child.Length != 0) yield return Expression.Block(new[]{owner},Expression.Assign(owner,value),
                Expression.IfThen(Expression.ReferenceNotEqual(owner,Expression.Constant(null,value.Type)),Expression.Block(child)));
            yield break;
        }
        if (!value.Type.IsValueType) {
            yield return Expression.Call(journal, ClosedMethod(visitTypedMethod, CurrentPlanner.TypedVisits, value.Type), value);
            yield break;
        }
        foreach (var field in Fields(value.Type))
            foreach (var call in VisitReferences(journal,Expression.Field(value,field),depth)) yield return call;
    }

    private static Capture MakeVisitor(Type type)
    {
        if (!Traversable(type)) return null;
        if (type == Boundary.Random) {
            int index = AllocatePage();
            return (j,obj) => Boundary.CaptureRandom(j,index,obj);
        }
        if (type.IsSZArray) return (Capture)typeof(IndustryKernelMonthUndo).GetMethod(nameof(VectorVisitor),BindingFlags.NonPublic | BindingFlags.Static)
            .MakeGenericMethod(type.GetElementType()).Invoke(null,null);
        if (type.IsArray) {
            int index = AllocatePage();
            return (j,obj) => {
                var array = (Array)obj;
                j.Save(index,array,(Array)array.Clone(),static (a,s) => Array.Copy(s,a,s.Length));
                if (CanReachMutable(type.GetElementType())) foreach (var item in array) j.Visit(item);
            };
        }
        var journal = Expression.Parameter(typeof(IndustryKernelMonthUndo));
        var target = Expression.Parameter(typeof(object));
        var instance = Expression.Variable(type);
        var fields = Fields(type);
        var capture = new List<Expression> { Expression.Assign(instance,Expression.Convert(target,type)) };
        var writable = fields.Where(f => !f.IsInitOnly).ToArray();
        if (!type.IsValueType && writable.Length != 0) {
            if (!UsePackedFields(type, writable) && Boundary.NativeObject?.IsAssignableFrom(type) != true &&
                type.GetMethod("Finalize",BindingFlags.Instance | BindingFlags.NonPublic)?.DeclaringType == typeof(object))
                capture.Add(CaptureObject(journal,target,type,writable));
            else foreach (var part in writable.Chunk(7)) capture.Add(CaptureFields(journal,instance,part));
        }
        foreach (var field in fields) capture.AddRange(VisitReferences(journal,Expression.Field(instance,field)));
        if (capture.Count == 1) return null;
        var accessor = PrepareAccessor(Expression.Lambda<Capture>(Expression.Block(new[]{instance},capture),journal,target));
        return (j, obj) => accessor.Current(j, obj);
    }

    // Compact rows can share a typed buffer instead of allocating a backup object per target.
    // Keep wide rows and rows containing larger structs on the reusable object path.
    private static bool UsePackedFields(Type type, FieldInfo[] fields)
    {
        if (fields.Length <= 7 && fields.All(field => !field.FieldType.IsValueType ||
            field.FieldType.IsPrimitive || field.FieldType.IsEnum)) return true;
        if (!type.IsGenericType) return false;
        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(List<>) || definition == typeof(Dictionary<,>) || definition == typeof(HashSet<>);
    }

    private static Expression CaptureObject(ParameterExpression journal, ParameterExpression target, Type type, FieldInfo[] writable)
    {
        var src = Expression.Parameter(typeof(object));
        var dst = Expression.Parameter(typeof(object));
#if DEBUG
        if (MonthTiming.UseBaseline)
        {
            var baselineCopies = new List<Expression>();
            var baselineClears = new List<Expression>();
            foreach (var field in writable)
            {
                var left = Expression.Field(Expression.Convert(dst, type), field);
                baselineCopies.Add(Expression.Assign(left, Expression.Field(Expression.Convert(src, type), field)));
                if (!field.FieldType.IsValueType || ContainsReferences(field.FieldType))
                    baselineClears.Add(Expression.Assign(left, Expression.Default(field.FieldType)));
            }
            var baselineCopy = PrepareAction(Expression.Lambda<Action<object, object>>(Expression.Block(baselineCopies.Append(Expression.Empty())), src, dst));
            var baselineClear = baselineClears.Count == 0 ? null : PrepareAccessor(Expression.Lambda<Action<object>>(
                Expression.Block(baselineClears.Append(Expression.Empty())), dst));
            Func<Page> baselinePage = () => new ObjectsPage(type, baselineCopy, baselineClear == null ? null : target => baselineClear.Current(target));
            return Expression.Call(journal, saveObjectMethod, Expression.Constant(AllocatePage()), target, Expression.Constant(baselinePage));
        }
#endif
        var source = Expression.Variable(type);
        var destination = Expression.Variable(type);
        // During a cold capture the interpreter otherwise casts both objects once per field.
        var toDestination = Expression.Assign(destination, Expression.Convert(dst, type));
        var copies = new List<Expression> { Expression.Assign(source, Expression.Convert(src, type)), toDestination };
        var clears = new List<Expression> { toDestination };
        foreach (var field in writable) {
            var left = Expression.Field(destination, field);
            copies.Add(Expression.Assign(left, Expression.Field(source, field)));
            if (!field.FieldType.IsValueType || ContainsReferences(field.FieldType)) clears.Add(Expression.Assign(left, Expression.Default(field.FieldType)));
        }
        copies.Add(Expression.Empty());
        var copy = PrepareAction(Expression.Lambda<Action<object,object>>(Expression.Block(new[] { source, destination }, copies), src, dst));
        var clear = clears.Count == 1 ? null : PrepareAccessor(Expression.Lambda<Action<object>>(
            Expression.Block(new[] { destination }, clears.Append(Expression.Empty())), dst));
        Func<Page> create = () => new ObjectsPage(type,copy,clear == null ? null : target => clear.Current(target));
        return Expression.Call(journal, saveObjectMethod, Expression.Constant(AllocatePage()), target, Expression.Constant(create));
    }

    private static readonly MethodInfo containsReferencesMethod = typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences));

    private static bool ContainsReferences(Type type)
    {
        var referenceContent = CurrentPlanner.ReferenceContent;
        if (!referenceContent.TryGetValue(type, out bool result))
            referenceContent[type] = result = (bool)containsReferencesMethod.MakeGenericMethod(type).Invoke(null, null);
        return result;
    }

    private static readonly MethodInfo visitLeafVectorMethod = typeof(IndustryKernelMonthUndo).GetMethod(nameof(VisitLeafVector), BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo visitTypedMethod = typeof(IndustryKernelMonthUndo).GetMethod(nameof(VisitTyped));
    private static readonly MethodInfo saveObjectMethod = typeof(IndustryKernelMonthUndo).GetMethod(nameof(SaveObject), BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo saveFieldsMethod = typeof(IndustryKernelMonthUndo).GetMethod(nameof(Save));

    private static MethodInfo ClosedMethod(MethodInfo definition, Dictionary<Type, MethodInfo> cache, Type type)
    {
        if (!cache.TryGetValue(type, out var method)) cache[type] = method = definition.MakeGenericMethod(type);
        return method;
    }

    // Seven fields fit in a flat ValueTuple. Compile both directions once per concrete type.
    private static Expression CaptureFields(ParameterExpression journal, ParameterExpression instance, FieldInfo[] fields)
    {
        var types = fields.Select(f=>f.FieldType).ToArray();
        var tuple = typeof(ValueTuple).Assembly.GetType("System.ValueTuple`" + fields.Length,true).MakeGenericType(types);
        var state = Expression.Parameter(tuple);
        var restore = fields.Select((f,i)=>(Expression)Expression.Assign(Expression.Field(instance,f),Expression.Field(state,"Item"+(i+1))));
        var apply = PrepareRestore(instance.Type, tuple, Expression.Block(restore.Append(Expression.Empty())), instance, state);
        var before = Expression.New(tuple.GetConstructor(types),fields.Select(f=>Expression.Field(instance,f)));
        return Expression.Call(journal, saveFieldsMethod.MakeGenericMethod(instance.Type, tuple), Expression.Constant(AllocatePage()), instance, before, Expression.Constant(apply));
    }

    private static readonly MethodInfo prepareRestore = typeof(IndustryKernelMonthUndo)
        .GetMethod(nameof(PrepareTypedRestore), BindingFlags.Static | BindingFlags.NonPublic);

    private static Delegate PrepareRestore(Type targetType, Type stateType, Expression body, ParameterExpression target, ParameterExpression state) =>
        (Delegate)prepareRestore.MakeGenericMethod(targetType, stateType).Invoke(null, new object[] { body, target, state });

    private static Action<T, TState> PrepareTypedRestore<T, TState>(Expression body, ParameterExpression target, ParameterExpression state) =>
        PrepareAction(Expression.Lambda<Action<T,TState>>(body, target, state), coldRestore: true);

    private static Capture ReferenceVectorVisitor<T>(int index) where T : class
    {
        return (journal,target) => {
            var vector = (T[])target;
            if (vector.Length == 0) return;
            journal.SaveVector(index, vector);
            foreach (var element in vector) journal.VisitTyped(element);
        };
    }

    private void SaveVector<T>(int index, T[] vector)
    {
        GrowPages(index);
        ((ArraysPage<T>)(pages[index] ??= new ArraysPage<T>())).Add(vector);
    }

    private static class VectorPage<T> { internal static readonly int Index = AllocatePage(); }

    private void VisitLeafVector<T>(T[] vector)
    {
        if (vector is { Length: > 0 } && seen.Add(vector)) SaveVector(VectorPage<T>.Index, vector);
    }

    private static Capture VectorVisitor<T>()
    {
        int index = VectorPage<T>.Index;
        if (!typeof(T).IsValueType && CanReachMutable(typeof(T)) && ReadOnlyLink(typeof(T)) == null) {
            // Use a typed array loop for reference slots, avoiding an expression delegate call
            // for each entry (including null slots). Value elements can contain several references.
            return (Capture)typeof(IndustryKernelMonthUndo).GetMethod(nameof(ReferenceVectorVisitor),BindingFlags.NonPublic | BindingFlags.Static)
                .MakeGenericMethod(typeof(T)).Invoke(null,new object[]{index});
        }
        var journal = Expression.Parameter(typeof(IndustryKernelMonthUndo));
        var item = Expression.Parameter(typeof(T));
        var calls = VisitReferences(journal,item).ToArray();
        var accessor = calls.Length == 0 ? null : PrepareAccessor(Expression.Lambda<Action<IndustryKernelMonthUndo,T>>(Expression.Block(calls),journal,item));
        return (j,obj) => {
            var vector=(T[])obj;
            if (vector.Length == 0) return;
            j.SaveVector(index, vector);
            if (accessor?.Current is { } visitItem) foreach (var element in vector) visitItem(j,element);
        };
    }
}
