using System.Diagnostics;
using SlimeGoals.Core.Diagnostics;

namespace SlimeGoals.Core.Tests.Diagnostics;

public class ForwardingTraceListenerTests
{
    private readonly List<(TraceEventType Level, string Text)> _sent = [];

    private ForwardingTraceListener Listener(int maxLength = 4000)
        => new((level, text) => _sent.Add((level, text)), maxLength);

    [Theory]
    [InlineData(TraceEventType.Error)]
    [InlineData(TraceEventType.Warning)]
    [InlineData(TraceEventType.Information)]
    public void An_event_goes_out_with_its_level_and_only_its_message(TraceEventType level)
    {
        Listener().TraceEvent(new TraceEventCache(), "testhost", level, 0, "Linha inválida ignorada em Goals");

        _sent.Should().Equal((level, "Linha inválida ignorada em Goals"));
    }

    [Fact]
    public void A_formatted_event_goes_out_formatted()
    {
        Listener().TraceEvent(null, "testhost", TraceEventType.Warning, 0, "{0} não encerrou em {1} s.", "Agendador", 5);

        _sent.Should().Equal((TraceEventType.Warning, "Agendador não encerrou em 5 s."));
    }

    [Fact]
    public void A_plain_line_goes_out_as_verbose()
    {
        var listener = Listener();

        listener.Write("sem quebra");
        listener.WriteLine("com quebra");

        _sent.Should().Equal((TraceEventType.Verbose, "sem quebra"), (TraceEventType.Verbose, "com quebra"));
    }

    [Fact]
    public void A_failure_goes_out_as_an_error()
    {
        Listener().Fail("estado impossível", "detalhe");

        _sent.Should().Equal((TraceEventType.Error, "estado impossível detalhe"));
    }

    [Fact]
    public void An_empty_message_is_not_sent()
    {
        var listener = Listener();

        listener.TraceEvent(null, "testhost", TraceEventType.Error, 0, "");
        listener.WriteLine(null);

        _sent.Should().BeEmpty();
    }

    [Fact]
    public void A_long_message_goes_out_in_pieces_cut_at_line_breaks()
    {
        var stack = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"   at Quadro{i:D2}()"));

        Listener(maxLength: 100).TraceEvent(null, "testhost", TraceEventType.Error, 0, stack);

        _sent.Should().HaveCountGreaterThan(1);
        _sent.Should().OnlyContain(s => s.Level == TraceEventType.Error && s.Text.Length <= 100);
        _sent.Should().OnlyContain(s => s.Text.StartsWith("   at Quadro", StringComparison.Ordinal),
            "cada pedaço começa numa linha inteira da pilha");
        string.Join("\n", _sent.Select(s => s.Text)).Should().Be(stack);
    }

    [Fact]
    public void A_line_longer_than_a_piece_is_cut_where_it_must()
    {
        var line = new string('x', 250);

        Listener(maxLength: 100).TraceEvent(null, "testhost", TraceEventType.Warning, 0, line);

        _sent.Select(s => s.Text.Length).Should().Equal(100, 100, 50);
        string.Concat(_sent.Select(s => s.Text)).Should().Be(line);
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        var text = new string('a', 99) + "😀" + "b";

        Listener(maxLength: 100).TraceEvent(null, "testhost", TraceEventType.Warning, 0, text);

        _sent.Select(s => s.Text).Should().Equal(new string('a', 99), "😀b");
    }

    [Fact]
    public void A_piece_shorter_than_a_surrogate_pair_is_refused()
    {
        var create = () => new ForwardingTraceListener((_, _) => { }, 1);

        create.Should().Throw<ArgumentOutOfRangeException>();
    }
}
