using System.Diagnostics;
using System.Reflection;
using SlimeGoals.Core.Diagnostics;
using AndroidLog = Android.Util.Log;

namespace SlimeGoals.Android;

/// <summary>
/// Leva o Trace ao logcat com a tag <see cref="Tag"/> e o nível de cada registro. O ouvinte padrão do .NET já escrevia
/// no logcat, mas com a tag do processo (<c>app_process64</c>), tudo como depuração e com um cabeçalho em linha
/// separada; ele sai, para cada registro aparecer uma vez só. O logcat só é lido pelo próprio app, pelo sistema e por
/// quem tem o aparelho no <c>adb</c>; e as mensagens passam pelo <see cref="TraceText"/>, sem títulos de metas.
/// </summary>
internal static class AndroidTraceLog
{
    /// <summary>A tag do logcat: <c>adb logcat -s SlimeGoals</c>.</summary>
    public const string Tag = "SlimeGoals";

    /// <summary>
    /// O registro do logcat tem cerca de 4 KB, contando a tag; 1000 caracteres cabem mesmo com 3 bytes cada em UTF-8.
    /// </summary>
    private const int MaxPiece = 1000;

    private static int s_installed;

    /// <summary>Acrescenta o ouvinte uma vez por processo e registra a versão, para marcar onde o processo começou.</summary>
    public static void Install()
    {
        if (Interlocked.Exchange(ref s_installed, 1) == 1)
            return;
        Trace.Listeners.Remove("Default");
        Trace.Listeners.Add(new ForwardingTraceListener(Write, MaxPiece));
        var version = typeof(AndroidTraceLog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0];
        Trace.TraceInformation($"Processo iniciado, versão {version}.");
    }

    private static void Write(TraceEventType level, string text)
    {
        switch (level)
        {
            case TraceEventType.Critical:
            case TraceEventType.Error:
                AndroidLog.Error(Tag, text);
                break;
            case TraceEventType.Warning:
                AndroidLog.Warn(Tag, text);
                break;
            case TraceEventType.Information:
                AndroidLog.Info(Tag, text);
                break;
            default:
                AndroidLog.Debug(Tag, text);
                break;
        }
    }
}
