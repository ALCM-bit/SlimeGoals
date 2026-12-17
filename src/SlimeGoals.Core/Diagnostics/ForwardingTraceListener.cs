using System.Diagnostics;
using System.Globalization;

namespace SlimeGoals.Core.Diagnostics;

/// <summary>
/// Repassa cada registro do Trace, com o nível, a uma função: no Android, o log do sistema (logcat). Sai só a mensagem,
/// sem o cabeçalho de origem e id do <see cref="TraceListener"/>. Uma mensagem maior que <c>maxLength</c> sai em pedaços,
/// cortados de preferência numa quebra de linha, porque o logcat trunca o registro longo e a pilha se perderia.
/// </summary>
public sealed class ForwardingTraceListener : TraceListener
{
    private readonly Action<TraceEventType, string> _send;
    private readonly int _maxLength;

    /// <param name="send">Recebe o nível e o texto; pode ser chamada de qualquer thread.</param>
    /// <param name="maxLength">O tamanho máximo de cada pedaço, em caracteres; no mínimo 2, para um par substituto.</param>
    public ForwardingTraceListener(Action<TraceEventType, string> send, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(send);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 2);
        _send = send;
        _maxLength = maxLength;
    }

    /// <summary>A função de envio responde pela própria concorrência; o Trace não precisa da trava global.</summary>
    public override bool IsThreadSafe => true;

    public override void Write(string? message) => Send(TraceEventType.Verbose, message);

    public override void WriteLine(string? message) => Send(TraceEventType.Verbose, message);

    public override void Fail(string? message, string? detailMessage)
        => Send(TraceEventType.Error, string.IsNullOrEmpty(detailMessage) ? message : $"{message} {detailMessage}");

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id,
        string? message)
    {
        if (Filter?.ShouldTrace(eventCache, source, eventType, id, message, null, null, null) == false)
            return;
        Send(eventType, message);
    }

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id,
        string? format, params object?[]? args)
    {
        if (Filter?.ShouldTrace(eventCache, source, eventType, id, format, args, null, null) == false)
            return;
        Send(eventType, args is { Length: > 0 } && format is not null
            ? string.Format(CultureInfo.InvariantCulture, format, args)
            : format);
    }

    private void Send(TraceEventType level, string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;
        var start = 0;
        while (text.Length - start > _maxLength)
        {
            // Corta na última quebra de linha que cabe; a quebra fica de fora dos dois pedaços.
            var newline = text.LastIndexOf('\n', start + _maxLength, _maxLength + 1);
            if (newline >= start)
            {
                SendPiece(level, text[start..newline]);
                start = newline + 1;
                continue;
            }
            var cut = start + _maxLength;
            if (char.IsHighSurrogate(text[cut - 1]))
                cut--;
            SendPiece(level, text[start..cut]);
            start = cut;
        }
        SendPiece(level, text[start..]);
    }

    private void SendPiece(TraceEventType level, string piece)
    {
        piece = piece.TrimEnd('\r');
        if (piece.Length > 0)
            _send(level, piece);
    }
}
