using System.Text.Json;
using System.Text.RegularExpressions;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Sync;

namespace SlimeGoals.Core.Tests.Sync;

public class SyncCodecTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 12, 30, 15, 123, TimeSpan.Zero);

    private static Goal FullGoal() => new()
    {
        Id = Guid.NewGuid(),
        Title = "Beber água",
        Recurrence = Recurrence.Weekly,
        Target = 8,
        Measure = Measure.Quantity,
        Unit = "copos",
        Icon = "droplet",
        Color = GoalColor.Amber,
        ReminderEveryMinutes = 90,
        ActiveFrom = new TimeOnly(8, 5),
        ActiveUntil = new TimeOnly(21, 45),
        ActiveDays = WeekDays.Monday | WeekDays.Friday,
        StartDate = new DateOnly(2026, 11, 1),
        EndDate = new DateOnly(2026, 12, 31),
        CreatedAt = T0,
        UpdatedAt = T0.AddHours(1),
        ArchivedAt = T0.AddDays(2),
    };

    /// <summary>O mesmo conteúdo como um aparelho do formato 1 a 3 o mandaria: a cor pelo nome, e não em RGB.</summary>
    private static string WithLegacyColor(string json, string name) =>
        Regex.Replace(json, "\"color\":\"#[0-9A-F]{6}\"", $"\"color\":\"{name}\"");

    [Fact]
    public void Goal_round_trips()
    {
        var goal = FullGoal();
        SyncCodec.DecodeGoal(SyncCodec.Encode(goal), SyncCodec.FormatVersion).Should().BeEquivalentTo(goal);
    }

    [Fact]
    public void Goal_with_only_required_fields_round_trips()
    {
        var goal = FullGoal() with { Unit = null, StartDate = null, EndDate = null, ArchivedAt = null };
        SyncCodec.DecodeGoal(SyncCodec.Encode(goal), SyncCodec.FormatVersion).Should().BeEquivalentTo(goal);
    }

    [Fact]
    public void Goal_does_not_carry_DeletedAt()
    {
        var goal = FullGoal() with { DeletedAt = T0 };
        SyncCodec.DecodeGoal(SyncCodec.Encode(goal), SyncCodec.FormatVersion).DeletedAt.Should().BeNull();
    }

    [Fact]
    public void Checkin_round_trips()
    {
        var checkin = new Checkin
        {
            Id = Guid.NewGuid(),
            GoalId = Guid.NewGuid(),
            DoneAt = T0,
            Amount = -2,
            Note = "ajuste",
            UpdatedAt = T0.AddMinutes(5),
            Compensation = new Compensation(new DateOnly(2026, 11, 2), [Guid.NewGuid(), Guid.NewGuid()]),
        };
        SyncCodec.DecodeCheckin(SyncCodec.Encode(checkin)).Should().BeEquivalentTo(checkin);
    }

    [Fact]
    public void Checkin_without_optionals_round_trips()
    {
        var checkin = new Checkin { Id = Guid.NewGuid(), GoalId = Guid.NewGuid(), DoneAt = T0, Amount = 1, UpdatedAt = T0 };
        SyncCodec.DecodeCheckin(SyncCodec.Encode(checkin)).Should().BeEquivalentTo(checkin);
    }

    [Fact]
    public void Unknown_enum_value_throws_FormatException()
    {
        var json = SyncCodec.Encode(FullGoal()).Replace("\"Weekly\"", "\"Yearly\"");
        var act = () => SyncCodec.DecodeGoal(json, SyncCodec.FormatVersion);
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Malformed_json_throws_FormatException()
    {
        var act1 = () => SyncCodec.DecodeGoal("{ não é json", SyncCodec.FormatVersion);
        var act2 = () => SyncCodec.DecodeCheckin("{}");
        act1.Should().Throw<FormatException>();
        act2.Should().Throw<FormatException>();
    }

    [Fact]
    public void Format_1_duration_goal_target_becomes_seconds()
    {
        var duration = FullGoal() with { Measure = Measure.Duration, Unit = null, Target = 90 };
        var quantity = FullGoal() with { Target = 90 };

        SyncCodec.DecodeGoal(WithLegacyColor(SyncCodec.Encode(duration), "Amber"), 1).Target.Should().Be(5400);
        SyncCodec.DecodeGoal(WithLegacyColor(SyncCodec.Encode(duration), "Amber"), 2).Target.Should().Be(90);
        SyncCodec.DecodeGoal(WithLegacyColor(SyncCodec.Encode(quantity), "Amber"), 1).Target.Should().Be(90);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void Goal_of_unreadable_version_throws_FormatException(int version)
    {
        var act = () => SyncCodec.DecodeGoal(SyncCodec.Encode(FullGoal()), version);
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Format_1_duration_goal_target_that_overflows_throws_FormatException()
    {
        var huge = FullGoal() with { Measure = Measure.Duration, Unit = null, Target = int.MaxValue / 60 + 1 };
        var act = () => SyncCodec.DecodeGoal(WithLegacyColor(SyncCodec.Encode(huge), "Amber"), 1);
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Format_1_duration_checkin_becomes_seconds()
    {
        var checkin = new Checkin { Id = Guid.NewGuid(), GoalId = Guid.NewGuid(), DoneAt = T0, Amount = -25, UpdatedAt = T0 };

        SyncCodec.FromFormat1Duration(checkin).Should().BeEquivalentTo(checkin with { Amount = -1500 });
    }

    [Fact]
    public void Format_1_duration_checkin_that_overflows_throws_FormatException()
    {
        var checkin = new Checkin { Id = Guid.NewGuid(), GoalId = Guid.NewGuid(), DoneAt = T0, Amount = int.MinValue / 60 - 1, UpdatedAt = T0 };
        var act = () => SyncCodec.FromFormat1Duration(checkin);
        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Payload_uses_invariant_formats()
    {
        using var doc = JsonDocument.Parse(SyncCodec.Encode(FullGoal()));
        var root = doc.RootElement;
        root.GetProperty("startDate").GetString().Should().Be("2026-11-01");
        root.GetProperty("activeFrom").GetString().Should().Be("08:05");
        root.GetProperty("activeUntil").GetString().Should().Be("21:45");
        root.GetProperty("createdAt").GetString().Should().Be(T0.ToString("O"));
    }

    [Fact]
    public void Tag_roundtrips()
    {
        var tag = new Tag { Id = TagIds.ForTag("saúde"), Name = "saúde", Color = GoalColor.Pink, UpdatedAt = T0, DeletedAt = T0.AddDays(1) };
        SyncCodec.DecodeTag(SyncCodec.Encode(tag), SyncCodec.FormatVersion).Should().BeEquivalentTo(tag);
        var live = tag with { DeletedAt = null };
        SyncCodec.DecodeTag(SyncCodec.Encode(live), SyncCodec.FormatVersion).Should().BeEquivalentTo(live);
    }

    [Fact]
    public void GoalTag_roundtrips()
    {
        var goalId = Guid.NewGuid();
        var link = new GoalTag { Id = TagIds.ForLink(goalId, "estudos"), GoalId = goalId, TagName = "estudos", UpdatedAt = T0, RemovedAt = T0.AddHours(2) };
        SyncCodec.DecodeGoalTag(SyncCodec.Encode(link)).Should().BeEquivalentTo(link);
        var live = link with { RemovedAt = null };
        SyncCodec.DecodeGoalTag(SyncCodec.Encode(live)).Should().BeEquivalentTo(live);
    }

    [Fact]
    public void Tag_with_unnormalized_name_is_FormatException()
    {
        var json = SyncCodec.Encode(new Tag { Id = Guid.NewGuid(), Name = "Estudos", Color = GoalColor.Purple, UpdatedAt = T0 });
        var link = SyncCodec.Encode(new GoalTag { Id = Guid.NewGuid(), GoalId = Guid.NewGuid(), TagName = "Estudos", UpdatedAt = T0 });
        var empty = SyncCodec.Encode(new Tag { Id = Guid.NewGuid(), Name = "", Color = GoalColor.Purple, UpdatedAt = T0 });
        var act1 = () => SyncCodec.DecodeTag(json, SyncCodec.FormatVersion);
        var act2 = () => SyncCodec.DecodeGoalTag(link);
        var act3 = () => SyncCodec.DecodeTag(empty, SyncCodec.FormatVersion);
        act1.Should().Throw<FormatException>();
        act2.Should().Throw<FormatException>();
        act3.Should().Throw<FormatException>();
    }

    [Fact]
    public void Goal_format_3_reads_like_format_2()
    {
        var json = WithLegacyColor(SyncCodec.Encode(FullGoal()), "Amber");
        SyncCodec.DecodeGoal(json, 3).Should().BeEquivalentTo(SyncCodec.DecodeGoal(json, 2));
    }

    [Fact]
    public void Format_6_is_unreadable()
    {
        SyncCodec.FormatVersion.Should().Be(5);
        var goal = () => SyncCodec.DecodeGoal(SyncCodec.Encode(FullGoal()), 6);
        var tag = () => SyncCodec.DecodeTag(SyncCodec.Encode(NewTag(GoalColor.Pink)), 6);
        goal.Should().Throw<FormatException>();
        tag.Should().Throw<FormatException>();
    }

    // Formato 5: descrição, etapas e marcas de etapa (spec Descricao_e_etapas_v1 §4.3)
    private static readonly Guid StepA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid StepB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Goal_with_description_and_steps_roundtrips_in_order()
    {
        var goal = FullGoal() with
        {
            Description = "Lembrar de\nrespirar",
            Steps = [new GoalStep(StepB, "Segunda"), new GoalStep(StepA, "Primeira")],
        };
        var decoded = SyncCodec.DecodeGoal(SyncCodec.Encode(goal), SyncCodec.FormatVersion);
        decoded.Should().BeEquivalentTo(goal);
        decoded.Steps.Select(s => s.Id).Should().Equal(StepB, StepA);
        SyncCodec.CarriesGoalDetails(SyncCodec.FormatVersion).Should().BeTrue();
    }

    [Fact]
    public void Goal_format_5_without_steps_decodes_to_empty()
    {
        var json = SyncCodec.Encode(FullGoal());
        json.Should().NotContain("steps");
        SyncCodec.DecodeGoal(json, 5).Steps.Should().BeEmpty();
    }

    [Fact]
    public void Goal_format_4_decodes_without_details_and_CarriesGoalDetails_is_false()
    {
        var goal = FullGoal() with { Description = "x", Steps = [new GoalStep(StepA, "a")] };
        var decoded = SyncCodec.DecodeGoal(SyncCodec.Encode(goal), 4);
        decoded.Description.Should().BeNull();
        decoded.Steps.Should().BeEmpty();
        for (var v = 1; v <= 4; v++) SyncCodec.CarriesGoalDetails(v).Should().BeFalse();
    }

    [Fact]
    public void Goal_step_without_text_is_FormatException()
    {
        var noText = SyncCodec.Encode(FullGoal()).TrimEnd('}') + ",\"steps\":[{\"id\":\"" + StepA + "\"}]}";
        var noId = SyncCodec.Encode(FullGoal()).TrimEnd('}') + ",\"steps\":[{\"text\":\"a\"}]}";
        var act1 = () => SyncCodec.DecodeGoal(noText, 5);
        var act2 = () => SyncCodec.DecodeGoal(noId, 5);
        act1.Should().Throw<FormatException>();
        act2.Should().Throw<FormatException>();
    }

    private static StepCheck NewCheck(DateOnly period) => new()
    {
        Id = StepCheckIds.For(Guid.Parse("33333333-3333-3333-3333-333333333333"), StepA, period),
        GoalId = Guid.Parse("33333333-3333-3333-3333-333333333333"),
        StepId = StepA,
        PeriodStart = period,
        Checked = true,
        UpdatedAt = T0,
    };

    [Fact]
    public void StepCheck_roundtrips_with_derived_id()
    {
        var check = NewCheck(new DateOnly(2026, 12, 7));
        var json = SyncCodec.Encode(check);
        json.Should().Contain("\"periodStart\":\"2026-12-07\"").And.Contain("\"checked\":true");
        SyncCodec.DecodeStepCheck(json).Should().BeEquivalentTo(check);
        SyncCodec.DecodeStepCheck(SyncCodec.Encode(check with { Checked = false })).Checked.Should().BeFalse();
    }

    [Fact]
    public void StepCheck_with_bad_period_is_FormatException()
    {
        var json = SyncCodec.Encode(NewCheck(new DateOnly(2026, 12, 7)));
        var bad = () => SyncCodec.DecodeStepCheck(json.Replace("2026-12-07", "07/12/2026"));
        var missing = () => SyncCodec.DecodeStepCheck(json.Replace("\"periodStart\"", "\"x\""));
        var empty = () => SyncCodec.DecodeStepCheck("{}");
        bad.Should().Throw<FormatException>();
        missing.Should().Throw<FormatException>();
        empty.Should().Throw<FormatException>();
    }

    // Formato 4: a cor como #RRGGBB (spec Cores_barra_e_Pomodoro_v1 §5.2)
    private static Tag NewTag(GoalColor color) =>
        new() { Id = TagIds.ForTag("saúde"), Name = "saúde", Color = color, UpdatedAt = T0 };

    [Fact]
    public void Format_4_carries_any_rgb_color()
    {
        var color = GoalColor.Parse("#123ABC");
        var goal = FullGoal() with { Color = color };
        var tag = NewTag(color);

        SyncCodec.Encode(goal).Should().Contain("\"color\":\"#123ABC\"");
        SyncCodec.Encode(tag).Should().Contain("\"color\":\"#123ABC\"");
        SyncCodec.DecodeGoal(SyncCodec.Encode(goal), 4).Should().BeEquivalentTo(goal);
        SyncCodec.DecodeTag(SyncCodec.Encode(tag), 4).Should().BeEquivalentTo(tag);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Older_formats_read_the_color_by_name(int version)
    {
        var json = WithLegacyColor(SyncCodec.Encode(FullGoal()), "Pink");
        SyncCodec.DecodeGoal(json, version).Color.Should().Be(GoalColor.Pink);
    }

    [Fact]
    public void Format_3_tag_reads_the_color_by_name() =>
        SyncCodec.DecodeTag(WithLegacyColor(SyncCodec.Encode(NewTag(GoalColor.Purple)), "Amber"), 3)
            .Color.Should().Be(GoalColor.Amber);

    [Fact]
    public void Color_in_the_other_format_is_FormatException()
    {
        var nameIn4 = () => SyncCodec.DecodeGoal(WithLegacyColor(SyncCodec.Encode(FullGoal()), "Pink"), 4);
        var tagNameIn4 = () => SyncCodec.DecodeTag(WithLegacyColor(SyncCodec.Encode(NewTag(GoalColor.Pink)), "Pink"), 4);
        var rgbIn3 = () => SyncCodec.DecodeGoal(SyncCodec.Encode(FullGoal() with { Color = GoalColor.Parse("#123ABC") }), 3);
        var tagRgbIn3 = () => SyncCodec.DecodeTag(SyncCodec.Encode(NewTag(GoalColor.Parse("#123ABC"))), 3);
        nameIn4.Should().Throw<FormatException>();
        tagNameIn4.Should().Throw<FormatException>();
        rgbIn3.Should().Throw<FormatException>();
        tagRgbIn3.Should().Throw<FormatException>();
    }
}
