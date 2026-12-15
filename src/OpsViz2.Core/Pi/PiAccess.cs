using System.Reflection;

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
/// (32-битный COM — работает в x86-сборке приложения).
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
        notes.Add(afReason);

        var com = PiSdkComPiReader.TryCreate(serverName, out var comReason);
        if (com is not null)
        {
            log = "PI SDK COM";
            return com;
        }
        notes.Add(comReason);

        log = string.Join("; ", notes);
        return null;
    }
}

/// <summary>
/// Чтение через AF SDK (OSIsoft.AFSDK.dll) — 64-битная .NET-библиотека PI System.
/// Подгружается по имени при старте; если её нет, просто недоступна.
/// </summary>
internal sealed class AfSdkPiReader : IPiPointReader
{
    private readonly object _server;
    private readonly Type _piPointType;
    private readonly Type _serverType;
    private readonly Type _modeType;
    private readonly object _mode;
    private readonly MethodInfo _findPoint;
    private readonly MethodInfo _recordedValue;

    public string ProviderName => "AF SDK";

    private AfSdkPiReader(object server, Type serverType, Type piPointType, Type modeType, object mode,
        MethodInfo findPoint, MethodInfo recordedValue)
    {
        _server = server;
        _serverType = serverType;
        _piPointType = piPointType;
        _modeType = modeType;
        _mode = mode;
        _findPoint = findPoint;
        _recordedValue = recordedValue;
    }

    public static AfSdkPiReader? TryCreate(string serverName, out string reason)
    {
        reason = "";
        Assembly? assembly = null;
        try
        {
            assembly = Assembly.Load("OSIsoft.AFSDK");
        }
        catch
        {
            // не в GAC — пробуем найти файл
        }

        if (assembly is null)
        {
            foreach (var candidate in FindAssemblies())
            {
                try
                {
                    assembly = Assembly.LoadFrom(candidate);
                    break;
                }
                catch
                {
                    // пробуем следующий
                }
            }
        }

        if (assembly is null)
        {
            reason = "AF SDK (OSIsoft.AFSDK) не найден";
            return null;
        }

        try
        {
            var serversType = assembly.GetType("OSIsoft.AF.PI.PIServers")
                              ?? throw new PiException("тип OSIsoft.AF.PI.PIServers не найден");
            var serverType = assembly.GetType("OSIsoft.AF.PI.PIServer")
                             ?? throw new PiException("тип OSIsoft.AF.PI.PIServer не найден");
            var pointType = assembly.GetType("OSIsoft.AF.PI.PIPoint")
                            ?? throw new PiException("тип OSIsoft.AF.PI.PIPoint не найден");
            var modeType = assembly.GetType("OSIsoft.AF.Asset.AFRetrievalMode")
                           ?? assembly.GetType("OSIsoft.AF.Data.AFRetrievalMode")
                           ?? throw new PiException("тип AFRetrievalMode не найден");

            object? servers = null;
            var ctor = serversType.GetConstructor(Type.EmptyTypes);
            if (ctor is not null) servers = ctor.Invoke(null);
            if (servers is null)
            {
                var getMethod = serversType.GetMethod("GetPIServers", BindingFlags.Public | BindingFlags.Static);
                if (getMethod is not null && getMethod.GetParameters().Length == 0)
                    servers = getMethod.Invoke(null, null);
            }
            if (servers is null) throw new PiException("не удалось создать PIServers");

            object? server = null;
            var itemProp = serversType.GetProperty("Item", new[] { typeof(string) });
            if (itemProp is not null)
                server = itemProp.GetValue(servers, new object[] { serverName });
            else
                server = serversType.InvokeMember("Item", BindingFlags.GetProperty, null, servers, new object[] { serverName });
            if (server is null) throw new PiException("сервер PI не найден: " + serverName);

            // FindPIPoint(PIServer, string)
            MethodInfo? find = pointType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "FindPIPoint"
                                     && m.GetParameters().Length == 2
                                     && m.GetParameters()[0].ParameterType == serverType
                                     && m.GetParameters()[1].ParameterType == typeof(string));
            if (find is null) throw new PiException("PIPoint.FindPIPoint(PIServer, string) не найден");

            // Режим выборки: AtOrBefore, если есть; иначе Auto
            var modeNames = Enum.GetNames(modeType);
            var modeName = modeNames.FirstOrDefault(n => n.Equals("AtOrBefore", StringComparison.OrdinalIgnoreCase))
                           ?? modeNames.FirstOrDefault(n => n.Equals("Auto", StringComparison.OrdinalIgnoreCase))
                           ?? modeNames[0];
            var mode = Enum.Parse(modeType, modeName, ignoreCase: true);

            MethodInfo? recorded = pointType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "RecordedValue"
                                     && m.GetParameters().Length == 3
                                     && m.GetParameters()[0].ParameterType == typeof(object)
                                     && m.GetParameters()[1].ParameterType == modeType
                                     && m.GetParameters()[2].ParameterType == typeof(string));
            if (recorded is null)
            {
                recorded = pointType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m => m.Name == "RecordedValue"
                                         && m.GetParameters().Length == 2
                                         && m.GetParameters()[0].ParameterType == typeof(object)
                                         && m.GetParameters()[1].ParameterType == modeType);
            }
            if (recorded is null) throw new PiException("PIPoint.RecordedValue не найден");

            return new AfSdkPiReader(server, serverType, pointType, modeType, mode, find, recorded);
        }
        catch (Exception ex)
        {
            reason = "AF SDK: " + ex.GetBaseException().Message;
            return null;
        }
    }

    private static IEnumerable<string> FindAssemblies()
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
        return result;
    }

    public double? ReadValueAt(string tag, DateTime moment)
    {
        try
        {
            var point = _findPoint.Invoke(null, new object[] { _server, tag })
                        ?? throw new PiException("тег не найден: " + tag);
            var args = _recordedValue.GetParameters().Length == 3
                ? new object?[] { moment, _mode, null }
                : new object?[] { moment, _mode };
            var afValue = _recordedValue.Invoke(point, args);
            if (afValue is null) return null;
            var value = afValue.GetType().GetProperty("Value")?.GetValue(afValue);
            return value is null or DBNull ? null : Convert.ToDouble(value);
        }
        catch (Exception ex) when (ex is not PiException)
        {
            throw new PiException("AF SDK: " + ex.GetBaseException().Message, ex);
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
/// Это 32-битный COM, поэтому реально работает в x86-сборке приложения.
/// </summary>
internal sealed class PiSdkComPiReader : IPiPointReader
{
    private readonly dynamic _pisdk;
    private readonly dynamic _server;
    private readonly dynamic _points;
    private readonly int _retrievalType;

    public string ProviderName => "PI SDK COM";

    private PiSdkComPiReader(dynamic pisdk, dynamic server, dynamic points, int retrievalType)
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
                         + (Environment.Is64BitProcess ? " или это 32-битный COM — нужна x86-сборка OpsViz2" : "");
                return null;
            }

            dynamic pisdk = Activator.CreateInstance(type)!;
            dynamic servers = pisdk.Servers;
            dynamic server = servers[serverName];
            if (server is null)
            {
                reason = "PI SDK COM: сервер не найден: " + serverName;
                return null;
            }
            try
            {
                if (!(bool)server.Connected) server.Open();
            }
            catch
            {
                // ошибку подключения покажем при чтении значения
            }
            return new PiSdkComPiReader(pisdk, server, server.PIPoints, PiSdkConstants.RtAtOrBefore());
        }
        catch (Exception ex)
        {
            reason = "PI SDK COM: " + ex.GetBaseException().Message;
            return null;
        }
    }

    public double? ReadValueAt(string tag, DateTime moment)
    {
        try
        {
            dynamic point = _points[tag];
            if (point is null) throw new PiException("тег не найден: " + tag);
            dynamic data = point.Data;
            dynamic value;
            try
            {
                // ArcValue(Time, RetrievalType) — как в макросе (rtAtOrBefore)
                value = data.ArcValue(moment, _retrievalType);
            }
            catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                // если сигнатура другая — без второго аргумента (rtAuto)
                value = data.ArcValue(moment);
            }
            object? raw = value.Value;
            return raw is null or DBNull ? null : Convert.ToDouble(raw);
        }
        catch (PiException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new PiException("PI SDK COM: " + ex.GetBaseException().Message, ex);
        }
    }

    public void Dispose()
    {
        // COM-объекты освободит GC
    }
}

/// <summary>Константы PI SDK. rtAtOrBefore: сначала пробуем взять из interop-сборки PISDK, иначе значение 2.</summary>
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
        return 2;
    }
}
