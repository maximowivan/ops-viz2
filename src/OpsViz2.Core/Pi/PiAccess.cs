using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;

namespace OpsViz2.Core.Pi;

/// <summary>Ошибка чтения значения из PI (тег не найден, сервер недоступен и т.п.).</summary>
public sealed class PiException : Exception
{
    public PiException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Чтение значения тега на момент времени (аналог PIArcVal / ArcValue из макросов).</summary>
public interface IPiPointReader : IDisposable
{
    string ProviderName { get; }
    /// <summary>Значение тега на момент времени (последнее записанное не позднее moment).</summary>
    double? ReadValueAt(string tag, DateTime moment);
}

public sealed class PiPointValue
{
    public DateTime Time { get; init; }
    public double? Value { get; init; }
}

public sealed class PiSeries
{
    public required string Tag { get; init; }
    public List<PiPointValue> Points { get; } = new();
    public string? Error { get; set; }
}

/// <summary>
/// Выбор способа доступа к PI: сначала AF SDK (64-бит, .NET), потом PI SDK COM
/// (работает и в 64-битном процессе, если PI SDK зарегистрирован как 64-битный COM;
/// иначе нужна x86-сборка приложения).
/// </summary>
public static class PiAccess
{
    public static IPiPointReader? TryCreate(string serverName, out string log)
    {
        var notes = new List<string>();

        var af = AfSdkPiReader.TryCreate(serverName, out var afReason);
        if (af is not null)
        {
            log = "AF SDK";
            return af;
        }
        notes.Add("AF SDK: " + afReason);

        var com = PiSdkComPiReader.TryCreate(serverName, out var comReason);
        if (com is not null)
        {
            log = "PI SDK COM";
            return com;
        }
        notes.Add("PI SDK COM: " + comReason);

        log = string.Join("; ", notes);
        return null;
    }

    /// <summary>Описание доступности провайдеров PI (для диагностики): AF SDK и PI SDK COM.</summary>
    public static string Probe(string serverName)
    {
        var sb = new StringBuilder();
        var af = AfSdkPiReader.TryCreate(serverName, out var afReason);
        if (af is not null)
        {
            sb.AppendLine("  AF SDK: доступен");
            af.Dispose();
        }
        else
        {
            sb.AppendLine("  AF SDK: недоступен — " + afReason);
        }

        var com = PiSdkComPiReader.TryCreate(serverName, out var comReason);
        if (com is not null)
        {
            sb.AppendLine("  PI SDK COM: доступен");
            com.Dispose();
        }
        else
        {
            sb.AppendLine("  PI SDK COM: недоступен — " + comReason);
        }
        return sb.ToString();
    }

    /// <summary>Проверка чтения одного тега по очереди каждым провайдером с подробностями ошибок.</summary>
    public static string TestRead(string serverName, string tag, DateTime moment)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Сервер PI: {serverName}");
        sb.AppendLine($"Тег: {tag}");
        sb.AppendLine($"Момент времени: {moment:dd.MM.yyyy HH:mm:ss}");
        sb.AppendLine();

        sb.AppendLine("AF SDK:");
        try
        {
            var af = AfSdkPiReader.TryCreate(serverName, out var afReason);
            if (af is null)
            {
                sb.AppendLine("  недоступен: " + afReason);
            }
            else
            {
                try
                {
                    var value = af.ReadValueAt(tag, moment);
                    sb.AppendLine("  OK: " + (value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : "значение отсутствует"));
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  ошибка чтения: " + Flatten(ex));
                }
                finally
                {
                    af.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("  ошибка: " + Flatten(ex));
        }

        sb.AppendLine();
        sb.AppendLine("PI SDK COM:");
        try
        {
            var com = PiSdkComPiReader.TryCreate(serverName, out var comReason);
            if (com is null)
            {
                sb.AppendLine("  недоступен: " + comReason);
            }
            else
            {
                try
                {
                    var value = com.ReadValueAt(tag, moment);
                    sb.AppendLine("  OK: " + (value.HasValue ? value.Value.ToString("0.###", CultureInfo.InvariantCulture) : "значение отсутствует"));
                }
                catch (Exception ex)
                {
                    sb.AppendLine("  ошибка чтения: " + Flatten(ex));
                }
                finally
                {
                    com.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("  ошибка: " + Flatten(ex));
        }

        return sb.ToString();
    }

    private static string Flatten(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException)
            parts.Add($"{e.GetType().Name}: {e.Message}");
        return string.Join(" -> ", parts);
    }
}

/// <summary>
/// Чтение через AF SDK (OSIsoft.AFSDK.dll) — .NET-библиотека PI System.
/// Сборка .NET Framework; в .NET 8 подгружается из папки PIPC\AF\PublicAssemblies\4.0
/// (или GAC) с подгрузкой зависимостей из той же папки.
/// </summary>
internal sealed class AfSdkPiReader : IPiPointReader
{
    private readonly object _server;
    private readonly Type _pointType;
    private readonly Type _serverType;
    private readonly object _mode;
    private readonly MethodInfo? _findPoint;
    private readonly MethodInfo _recordedValue;
    private readonly PropertyInfo? _pointsProperty;

    public string ProviderName => "AF SDK";

    private AfSdkPiReader(object server, Type serverType, Type pointType, object mode,
        MethodInfo? findPoint, PropertyInfo? pointsProperty, MethodInfo recordedValue)
    {
        _server = server;
        _serverType = serverType;
        _pointType = pointType;
        _mode = mode;
        _findPoint = findPoint;
        _pointsProperty = pointsProperty;
        _recordedValue = recordedValue;
    }

    static AfSdkPiReader()
    {
        // Если AF SDK и его зависимости лежат в PIPC\AF\PublicAssemblies\4.0 — подгружаем оттуда.
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (name.Name is null) return null;
            try
            {
                foreach (var dir in SdkDirs.ToList())
                {
                    var candidate = Path.Combine(dir, name.Name + ".dll");
                    if (File.Exists(candidate))
                        return context.LoadFromAssemblyPath(candidate);
                }
            }
            catch
            {
                // пробуем GAC
            }

            // GAC .NET Framework (.NET 8 сам туда не ходит): GAC_MSIL / GAC_32 / GAC_64
            try
            {
                var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                foreach (var gacKind in new[] { "GAC_MSIL", "GAC_32", "GAC_64" })
                {
                    var root = Path.Combine(winDir, @"Microsoft.NET\assembly", gacKind, name.Name);
                    if (!Directory.Exists(root)) continue;
                    foreach (var versionDir in Directory.EnumerateDirectories(root))
                    {
                        var dll = Path.Combine(versionDir, name.Name + ".dll");
                        if (File.Exists(dll)) return context.LoadFromAssemblyPath(dll);
                    }
                }
            }
            catch
            {
                // не нашли — пусть скажет загрузчик
            }
            return null;
        };
    }

    private static readonly List<string> SdkDirs = new();

    public static AfSdkPiReader? TryCreate(string serverName, out string reason)
    {
        reason = "";
        try
        {
            var (assembly, loadError) = LoadAfSdk();
            if (assembly is null)
            {
                reason = loadError;
                return null;
            }

            var types = SafeTypes(assembly);
            Type? Find(string simpleName) => types.FirstOrDefault(t => t.Name == simpleName);
            var serversType = Find("PIServers") ?? throw new PiException("тип OSIsoft.AF.PI.PIServers не найден");
            var serverType = Find("PIServer") ?? throw new PiException("тип OSIsoft.AF.PI.PIServer не найден");
            var pointType = Find("PIPoint") ?? throw new PiException("тип OSIsoft.AF.PI.PIPoint не найден");
            var modeType = Find("AFRetrievalMode") ?? throw new PiException("тип AFRetrievalMode не найден");

            object? servers = null;
            var ctor = serversType.GetConstructor(Type.EmptyTypes);
            if (ctor is not null) servers = ctor.Invoke(null);
            if (servers is null)
            {
                var factory = serversType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(m => m.Name == "GetPIServers" && m.GetParameters().Length == 0);
                if (factory is not null) servers = factory.Invoke(null, null);
            }
            if (servers is null) throw new PiException("не удалось создать PIServers");

            object? server = null;
            try
            {
                var itemProp = serversType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(p => p.GetIndexParameters().Length == 1
                                         && p.GetIndexParameters()[0].ParameterType == typeof(string));
                if (itemProp is not null)
                    server = itemProp.GetValue(servers, new object[] { serverName });
                if (server is null)
                    server = serversType.InvokeMember("Item", BindingFlags.GetProperty, null, servers, new object[] { serverName });
            }
            catch
            {
                // пробуем конструктор PIServer(имя)
                try
                {
                    var serverCtor = serverType.GetConstructor(new[] { typeof(string) });
                    if (serverCtor is not null) server = serverCtor.Invoke(new object[] { serverName });
                }
                catch
                {
                    // разберём ниже
                }
            }
            if (server is null) throw new PiException("сервер PI не найден: " + serverName);

            try
            {
                var connect = serverType.GetMethod("Connect", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                connect?.Invoke(server, null);
            }
            catch
            {
                // соединение произойдёт по первому чтению; ошибку покажет чтение
            }

            MethodInfo? find = pointType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "FindPIPoint")
                .OrderBy(m => m.GetParameters().Length)
                .FirstOrDefault(m =>
                {
                    var ps = m.GetParameters();
                    return ps.Length == 2 && ps[0].ParameterType.IsInstanceOfType(server) && ps[1].ParameterType == typeof(string);
                });
            PropertyInfo? pointsProp = null;
            if (find is null)
                pointsProp = serverType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(p => p.Name == "PIPoints");

            var modeNames = Enum.GetNames(modeType);
            var modeName = modeNames.FirstOrDefault(n => n.Equals("AtOrBefore", StringComparison.OrdinalIgnoreCase))
                           ?? modeNames.FirstOrDefault(n => n.Equals("Auto", StringComparison.OrdinalIgnoreCase))
                           ?? modeNames[0];
            var mode = Enum.Parse(modeType, modeName, ignoreCase: true);

            MethodInfo? recorded = pointType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.Name == "RecordedValue")
                .FirstOrDefault(m =>
                {
                    var ps = m.GetParameters();
                    return ps.Length == 3
                           && ps[1].ParameterType == modeType
                           && ps[2].ParameterType == typeof(string);
                });
            if (recorded is null)
            {
                recorded = pointType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(m => m.Name == "RecordedValue")
                    .FirstOrDefault(m =>
                    {
                        var ps = m.GetParameters();
                        return ps.Length == 2 && ps[1].ParameterType == modeType;
                    });
            }
            if (recorded is null) throw new PiException("PIPoint.RecordedValue не найден");

            return new AfSdkPiReader(server, serverType, pointType, mode, find, pointsProp, recorded);
        }
        catch (Exception ex)
        {
            reason = Flatten(ex);
            return null;
        }
    }

    private static string Flatten(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException)
            parts.Add(e.GetType().Name + ": " + e.Message);
        return string.Join(" -> ", parts);
    }

    private static Type[] SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null).Select(t => t!).ToArray();
        }
    }

    private static (Assembly? Assembly, string Error) LoadAfSdk()
    {
        // уже загружена?
        var loaded = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(a => a.GetName().Name == "OSIsoft.AFSDK");
        if (loaded is not null) return (loaded, "");

        try
        {
            var byName = Assembly.Load("OSIsoft.AFSDK");
            RememberDir(byName);
            return (byName, "");
        }
        catch
        {
            // по имени не вышло — ищем файл
        }

        var errors = new List<string>();
        foreach (var path in FindAssemblies())
        {
            try
            {
                RememberDirFromPath(path);
                var asm = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path));
                return (asm, "");
            }
            catch (Exception ex)
            {
                errors.Add(Path.GetFileName(path) + ": " + Flatten(ex));
            }
        }

        if (errors.Count == 0)
            return (null, "AfSdk (OSIsoft.AFSDK.dll) не найден в GAC и PIPC/OSIsoft");
        return (null, string.Join(" | ", errors.Distinct().Take(3)));
    }

    private static void RememberDir(Assembly asm)
    {
        try
        {
            if (!string.IsNullOrEmpty(asm.Location)) RememberDirFromPath(asm.Location);
        }
        catch
        {
            // не критично
        }
    }

    private static void RememberDirFromPath(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(dir)) return;
            lock (SdkDirs)
                if (!SdkDirs.Contains(dir, StringComparer.OrdinalIgnoreCase))
                    SdkDirs.Add(dir);
        }
        catch
        {
            // не критично
        }
    }

    private static List<string> FindAssemblies()
    {
        var result = new List<string>();
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var roots = new[]
        {
            Path.Combine(pf, "OSIsoft"), Path.Combine(pf, "PIPC"),
            Path.Combine(pf86, "OSIsoft"), Path.Combine(pf86, "PIPC"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\assembly\GAC_MSIL\OSIsoft.AFSDK")
        };
        foreach (var root in roots)
        {
            if (result.Count >= 3) break;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            var queue = new Queue<(string Dir, int Depth)>();
            queue.Enqueue((root, 0));
            while (queue.Count > 0 && result.Count < 3)
            {
                var (dir, depth) = queue.Dequeue();
                try
                {
                    foreach (var file in Directory.EnumerateFiles(dir, "OSIsoft.AFSDK.dll"))
                    {
                        result.Add(file);
                        if (result.Count >= 3) break;
                    }
                    if (depth >= 5) continue;
                    foreach (var sub in Directory.EnumerateDirectories(dir))
                        queue.Enqueue((sub, depth + 1));
                }
                catch
                {
                    // недоступные папки пропускаем
                }
            }
        }

        // GAC: файл лежит глубже (GAC_MSIL\OSIsoft.AFSDK\<version>__<token>\OSIsoft.AFSDK.dll)
        foreach (var candidate in FindInGac())
            if (!result.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                result.Add(candidate);
        return result;
    }

    private static IEnumerable<string> FindInGac()
    {
        var gacRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            @"Microsoft.NET\assembly\GAC_MSIL\OSIsoft.AFSDK");
        if (!Directory.Exists(gacRoot)) yield break;
        foreach (var versionDir in Directory.EnumerateDirectories(gacRoot))
        {
            var dll = Path.Combine(versionDir, "OSIsoft.AFSDK.dll");
            if (File.Exists(dll)) yield return dll;
        }
    }

    private object? FindPoint(string tag)
    {
        if (_findPoint is not null)
            return _findPoint.Invoke(null, new object[] { _server, tag });
        var points = _pointsProperty?.GetValue(_server);
        if (points is null) return null;
        return points.GetType().InvokeMember("Item", BindingFlags.GetProperty, null, points, new object[] { tag });
    }

    public double? ReadValueAt(string tag, DateTime moment)
    {
        try
        {
            var point = FindPoint(tag) ?? throw new PiException("тег не найден: " + tag);
            var args = _recordedValue.GetParameters().Length == 3
                ? new object?[] { moment, _mode, null }
                : new object?[] { moment, _mode };
            var afValue = _recordedValue.Invoke(point, args);
            if (afValue is null) return null;
            var value = afValue.GetType().GetProperty("Value")?.GetValue(afValue);
            return value is null or DBNull ? null : Convert.ToDouble(value, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is not PiException)
        {
            throw new PiException("AF SDK: " + Flatten(ex.GetBaseException()), ex);
        }
    }

    public void Dispose()
    {
        try
        {
            var disconnect = _serverType.GetMethod("Disconnect", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            disconnect?.Invoke(_server, null);
        }
        catch
        {
            // не критично
        }
    }
}

/// <summary>
/// Чтение через PI SDK COM (PISDK.PISDK, как в макросах Excel: Servers → PIPoints → Data.ArcValue).
/// Вызовы идут через IDispatch (InvokeMember), а не dynamic: dynamic-биндер .NET не умеет
/// приводить DateTime к параметру ArcValue («Could not convert argument 0»).
/// </summary>
internal sealed class PiSdkComPiReader : IPiPointReader
{
    private readonly object _pisdk;
    private readonly object _server;
    private readonly object _points;
    private readonly int _retrievalType;

    public string ProviderName => "PI SDK COM";

    private PiSdkComPiReader(object pisdk, object server, object points, int retrievalType)
    {
        _pisdk = pisdk;
        _server = server;
        _points = points;
        _retrievalType = retrievalType;
    }

    public static PiSdkComPiReader? TryCreate(string serverName, out string reason)
    {
        reason = "";
        try
        {
            var type = Type.GetTypeFromProgID("PISDK.PISDK");
            if (type is null)
            {
                reason = "PI SDK COM (PISDK.PISDK) не зарегистрирован"
                         + (Environment.Is64BitProcess ? " (возможно, он только 32-битный — тогда нужна x86-сборка OpsViz2)" : "");
                return null;
            }

            dynamic pisdk = Activator.CreateInstance(type)!;
            dynamic servers = pisdk.Servers;
            dynamic server = servers[serverName];
            if (server is null)
            {
                reason = "сервер не найден в PI SDK: " + serverName;
                return null;
            }

            try
            {
                if (!(bool)server.Connected) server.Open();
            }
            catch
            {
                // ошибку подключения покажет чтение значения
            }

            dynamic points = server.PIPoints;
            return new PiSdkComPiReader((object)pisdk, (object)server, (object)points, PiSdkConstants.RtAtOrBefore());
        }
        catch (Exception ex)
        {
            reason = Flatten(ex);
            return null;
        }
    }

    private static string Flatten(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e is not null; e = e.InnerException)
            parts.Add(e.GetType().Name + ": " + e.Message);
        return string.Join(" -> ", parts);
    }

    // --- прямой вызов IDispatch::Invoke (без dynamic/reflection quirks) ---
    [ComImport, Guid("00020400-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDispatchRaw
    {
        [PreserveSig] int GetTypeInfoCount(out int pctinfo);
        [PreserveSig] int GetTypeInfo(int iTInfo, int lcid, out IntPtr ppTInfo);
        [PreserveSig] int GetIDsOfNames(ref Guid riid,
            [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] rgszNames,
            int cNames, int lcid, out int rgDispId);
        [PreserveSig] int Invoke(int dispIdMember, ref Guid riid, int lcid, int wFlags,
            ref DispParams pDispParams, IntPtr pVarResult, IntPtr pExcepInfo, out int puArgErr);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispParams
    {
        public IntPtr rgvarg;
        public IntPtr rgdispidNamedArgs;
        public int cArgs;
        public int cNamedArgs;
    }

    private const short VtEmpty = 0, VtNull = 1, VtI4 = 3, VtR8 = 5, VtDate = 7, VtBstr = 8, VtDispatch = 9, VtError = 10, VtUnknown = 13;
    private const int DispEParamNotFound = unchecked((int)0x80020004);
    private static int VariantSize => IntPtr.Size == 8 ? 24 : 16;

    private static void WriteVariant(IntPtr ptr, short vt, double d = 0, int i = 0, IntPtr? ptrValue = null)
    {
        for (var k = 0; k < VariantSize; k++) Marshal.WriteByte(ptr, k, 0);
        Marshal.WriteInt16(ptr, 0, vt);
        switch (vt)
        {
            case VtDate:
            case VtR8:
                Marshal.WriteInt64(ptr, 8, BitConverter.DoubleToInt64Bits(d));
                break;
            case VtI4:
            case VtError:
                Marshal.WriteInt32(ptr, 8, i);
                break;
            case VtDispatch:
            case VtUnknown:
                if (IntPtr.Size == 8) Marshal.WriteIntPtr(ptr, 8, ptrValue ?? IntPtr.Zero);
                else Marshal.WriteInt32(ptr, 8, (ptrValue ?? IntPtr.Zero).ToInt32());
                break;
        }
    }

    private static string HrText(int hr)
    {
        try { return Marshal.GetExceptionForHR(hr)?.Message ?? $"0x{hr:X8}"; }
        catch { return $"0x{hr:X8}"; }
    }

    private object InvokeArcValue(object data, DateTime moment)
    {
        IDispatchRaw? dispatch = data as IDispatchRaw;
        if (dispatch is null)
        {
            try
            {
                var unk = Marshal.GetIUnknownForObject(data);
                try { dispatch = (IDispatchRaw)Marshal.GetTypedObjectForIUnknown(unk, typeof(IDispatchRaw)); }
                finally { Marshal.Release(unk); }
            }
            catch
            {
                throw new PiException("объект не поддерживает IDispatch");
            }
        }

        var iidNull = Guid.Empty;
        var hr = dispatch.GetIDsOfNames(ref iidNull, new[] { "ArcValue" }, 1, 0x0409, out var dispid);
        if (hr < 0) throw new PiException("GetIDsOfNames(ArcValue): " + HrText(hr));

        var timeText = moment.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        var oa = moment.ToOADate();
        // (тип времени, третий аргумент: MISSING / null / нет совсем)
        var attempts = new (short TimeVt, int Third)[]
        {
            (VtDate, 3),   // 3 = VT_DISPATCH nullptr (как asynchStatus=None в python-примерах)
            (VtDate, 0),   // 0 = DISP_E_PARAMNOTFOUND (missing)
            (VtDate, 1),   // 1 = VT_NULL
            (VtDate, 2),   // 2 = не передавать третий (2 аргумента)
            (VtBstr, 3),
            (VtBstr, 0),
            (VtBstr, 1),
            (VtBstr, 2),
            (VtR8, 3),
            (VtR8, 0),
            (VtR8, 1),
            (VtR8, 2),
        };

        var errors = new List<string>();
        foreach (var attempt in attempts)
        {
            IntPtr bstr = IntPtr.Zero, argsMem = IntPtr.Zero, resultMem = IntPtr.Zero, excepMem = IntPtr.Zero;
            try
            {
                var count = attempt.Third == 2 ? 2 : 3;
                argsMem = Marshal.AllocHGlobal(VariantSize * count);
                var idx = 0;
                if (attempt.Third == 0) WriteVariant(argsMem + idx++ * VariantSize, VtError, i: DispEParamNotFound);
                else if (attempt.Third == 1) WriteVariant(argsMem + idx++ * VariantSize, VtNull);
                else if (attempt.Third == 3) WriteVariant(argsMem + idx++ * VariantSize, VtDispatch, ptrValue: IntPtr.Zero);
                WriteVariant(argsMem + idx++ * VariantSize, VtI4, i: _retrievalType);

                if (attempt.TimeVt == VtBstr)
                {
                    bstr = Marshal.StringToBSTR(timeText);
                    WriteVariant(argsMem + idx * VariantSize, VtBstr, ptrValue: bstr);
                }
                else if (attempt.TimeVt == VtDate) WriteVariant(argsMem + idx * VariantSize, VtDate, d: oa);
                else WriteVariant(argsMem + idx * VariantSize, VtR8, d: oa);

                resultMem = Marshal.AllocHGlobal(VariantSize);
                for (var k = 0; k < VariantSize; k++) Marshal.WriteByte(resultMem, k, 0);
                excepMem = Marshal.AllocHGlobal(IntPtr.Size * 8);

                var dp = new DispParams { rgvarg = argsMem, rgdispidNamedArgs = IntPtr.Zero, cArgs = count, cNamedArgs = 0 };
                hr = dispatch.Invoke(dispid, ref iidNull, 0x0409, 1, ref dp, resultMem, excepMem, out var argErr);
                if (hr >= 0)
                {
                    var vt = Marshal.ReadInt16(resultMem, 0);
                    if (vt == VtEmpty || vt == VtNull) return null!;
                    var p = IntPtr.Size == 8 ? Marshal.ReadIntPtr(resultMem, 8) : new IntPtr(Marshal.ReadInt32(resultMem, 8));
                    if (p == IntPtr.Zero) return null!;
                    try { return Marshal.GetObjectForIUnknown(p); }
                    finally { Marshal.Release(p); }
                }
                var timeKind = attempt.TimeVt == VtBstr ? "str" : attempt.TimeVt == VtDate ? "date" : "r8";
                errors.Add($"{HrText(hr)} (argErr={argErr}, args={count}, time={timeKind}, third={attempt.Third})");
            }
            catch (Exception ex)
            {
                errors.Add(Flatten(ex));
            }
            finally
            {
                if (bstr != IntPtr.Zero) Marshal.FreeBSTR(bstr);
                if (argsMem != IntPtr.Zero) Marshal.FreeHGlobal(argsMem);
                if (resultMem != IntPtr.Zero) Marshal.FreeHGlobal(resultMem);
                if (excepMem != IntPtr.Zero) Marshal.FreeHGlobal(excepMem);
            }
        }

        throw new PiException("ArcValue не вызвался: " + string.Join(" | ", errors.Distinct().Take(4)));
    }

    // --- раннее связывание через vtable интерфейса _PIData (IID из Interop.PISDK) ---
    // Слот 12 в vtable — ArcValue (после IUnknown и 12 методов свойств _PIData).
    // Методы-заглушки стоят только чтобы занять слоты; вызывается только ArcValue.
    [ComImport, Guid("1CB86961-CE23-11D2-BF1D-0060B0290178"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPIDataVtable
    {
        [PreserveSig] int Slot0(); [PreserveSig] int Slot1(); [PreserveSig] int Slot2(); [PreserveSig] int Slot3();
        [PreserveSig] int Slot4(); [PreserveSig] int Slot5(); [PreserveSig] int Slot6(); [PreserveSig] int Slot7();
        [PreserveSig] int Slot8(); [PreserveSig] int Slot9(); [PreserveSig] int Slot10(); [PreserveSig] int Slot11();
        [return: MarshalAs(UnmanagedType.Interface)]
        object ArcValue([In, MarshalAs(UnmanagedType.Struct)] object timeStamp, [In] int mode,
            [In, MarshalAs(UnmanagedType.Interface)] object? asynchStatus);
    }

    public double? ReadValueAt(string tag, DateTime moment)
    {
        try
        {
            dynamic points = _points;
            dynamic? point = points[tag];
            if (point is null) throw new PiException("тег не найден: " + tag);
            dynamic dataDynamic = point.Data;
            object data = (object)dataDynamic;

            object? value = null;
            string? vtableError = null;
            try
            {
                value = ((IPIDataVtable)data).ArcValue(moment, _retrievalType, null);
            }
            catch (Exception ex)
            {
                vtableError = Flatten(ex);
            }

            if (value is null)
            {
                try
                {
                    value = InvokeArcValue(data, moment);
                }
                catch (PiException ex)
                {
                    throw new PiException((vtableError is not null ? "vtable: " + vtableError + "; " : "") + ex.Message, ex);
                }
            }
            if (value is null) throw new PiException("ArcValue вернул null");

            var raw = value.GetType().InvokeMember("Value", BindingFlags.GetProperty, null, value, null);
            return raw is null or DBNull ? null : Convert.ToDouble(raw, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is not PiException)
        {
            throw new PiException("PI SDK COM: " + Flatten(ex), ex);
        }
    }

    public void Dispose()
    {
        // COM-объекты освободит GC
    }
}

/// <summary>Константы PI SDK. rtAtOrBefore = 1 (проверено по Interop.PISDK: rtAtOrBefore=1, rtAtOrAfter=2).</summary>
internal static class PiSdkConstants
{
    public static int RtAtOrBefore()
    {
        try
        {
            var interop = Assembly.Load("PISDK");
            var enumType = interop.GetType("PISDK.RetrievalTypeConstants");
            if (enumType is not null && enumType.IsEnum)
            {
                var name = Enum.GetNames(enumType).FirstOrDefault(n => n.Equals("rtAtOrBefore", StringComparison.OrdinalIgnoreCase));
                if (name is not null) return Convert.ToInt32(Enum.Parse(enumType, name));
            }
        }
        catch
        {
            // interop-сборки нет — берём известное значение enum PI SDK
        }
        return 1;
    }
}
