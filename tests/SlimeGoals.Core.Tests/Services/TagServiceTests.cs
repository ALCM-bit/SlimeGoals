using Microsoft.Extensions.Time.Testing;
using SlimeGoals.Core.Domain;
using SlimeGoals.Core.Services;
using SlimeGoals.Core.Tests.Validation;
using SlimeGoals.Core.Validation;
using SlimeGoals.Testing;

namespace SlimeGoals.Core.Tests.Services;

public class TagServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(T0);
    private readonly InMemoryTagRepository _tags = new();
    private readonly InMemoryGoalRepository _goals;
    private readonly TagService _service;
    private readonly GoalService _goalService;

    public TagServiceTests()
    {
        _goals = new InMemoryGoalRepository(tags: _tags);
        _service = new TagService(_tags, _goals, _time);
        _goalService = new GoalService(_goals, new InMemoryCheckinRepository(), new InMemoryTimerRepository(), _time, tags: _tags);
    }

    private static Tag NewTag(string name, GoalColor color, DateTimeOffset at, DateTimeOffset? deletedAt = null) =>
        new() { Id = TagIds.ForTag(name), Name = name, Color = color, UpdatedAt = at, DeletedAt = deletedAt };

    private static GoalTag NewLink(Guid goal, string name, DateTimeOffset at, DateTimeOffset? removedAt = null) =>
        new() { Id = TagIds.ForLink(goal, name), GoalId = goal, TagName = name, UpdatedAt = at, RemovedAt = removedAt };

    private Task Seed(IEnumerable<Tag>? tags = null, IEnumerable<GoalTag>? links = null) =>
        _tags.SaveAsync(new TagChanges([.. tags ?? []], [.. links ?? []]));

    private async Task<Goal> GoalWith(params string[] tags) =>
        await _goalService.CreateAsync(GoalValidatorTests.Valid() with { Tags = tags });

    [Fact]
    public async Task With_the_whole_palette_in_use_the_color_follows_the_visible_count()
    {
        // As 12 da paleta e mais uma: 13 visíveis, a nova tag fica com a da posição 13 mod 12
        await Seed([.. GoalColor.Palette.Select((c, i) => NewTag($"t{i}", c, T0)), NewTag("extra", GoalColor.Purple, T0)]);

        var created = await _service.CreateAsync("nova");

        created.Color.Should().Be(GoalColor.Palette[13 % 12]);
    }

    [Fact]
    public async Task A_custom_color_in_use_does_not_take_a_palette_slot()
    {
        await Seed([NewTag("a", GoalColor.Parse("#123ABC"), T0)]);

        var created = await _service.CreateAsync("nova");

        created.Color.Should().Be(GoalColor.Purple);
    }

    [Fact]
    public async Task Create_normalizes_and_picks_first_unused_color()
    {
        await Seed([NewTag("a", GoalColor.Purple, T0)]);

        var created = await _service.CreateAsync("  Saúde   Física ");

        created.Name.Should().Be("saúde física");
        created.Color.Should().Be(GoalColor.Pink);
        _tags.Tags.Should().ContainSingle(t => t.Name == "saúde física" && t.UpdatedAt == T0 && t.DeletedAt == null);
    }

    [Fact]
    public async Task Create_existing_returns_it_without_writing()
    {
        await Seed([NewTag("estudos", GoalColor.Green, T0.AddDays(-1))]);
        var writes = _tags.Writes;

        var created = await _service.CreateAsync("Estudos");

        created.Should().Be(new TagSummary("estudos", GoalColor.Green, 0, 0));
        _tags.Writes.Should().Be(writes);
    }

    [Fact]
    public async Task Create_deleted_reactivates_with_new_updated_at()
    {
        var late = T0.AddHours(1);
        await Seed([NewTag("estudos", GoalColor.Green, late, late)]);

        var created = await _service.CreateAsync("estudos");

        created.Color.Should().Be(GoalColor.Green);
        _tags.Tags.Should().ContainSingle().Which.Should().Match<Tag>(t =>
            t.DeletedAt == null && t.UpdatedAt == late.AddMilliseconds(1));
    }

    [Theory]
    [InlineData("   ", "Dê um nome à tag.")]
    [InlineData("abcdefghijklmnopqrstuvwxy", "A tag pode ter até 24 caracteres.")]
    public async Task Create_invalid_throws_with_message(string raw, string message)
    {
        var act = () => _service.CreateAsync(raw);

        (await act.Should().ThrowAsync<GoalValidationException>())
            .Which.Errors.Should().ContainSingle().Which.Should().Be(new ValidationError("Name", message));
    }

    [Fact]
    public async Task Change_color_bumps_updated_at_past_known_plus_1ms()
    {
        var future = T0.AddHours(2);
        await Seed([NewTag("estudos", GoalColor.Purple, future)]);

        await _service.ChangeColorAsync("Estudos", GoalColor.Amber);

        _tags.Tags.Should().ContainSingle().Which.Should().Match<Tag>(t =>
            t.Color == GoalColor.Amber && t.UpdatedAt == future.AddMilliseconds(1));
    }

    [Fact]
    public async Task Rename_moves_links_and_deletes_old_with_same_instant()
    {
        var goal = await GoalWith("velho");
        await Seed([NewTag("velho", GoalColor.Green, T0.AddDays(-1))]);
        _time.Advance(TimeSpan.FromHours(1));
        var now = _time.GetUtcNow();

        await _service.RenameAsync("velho", "Novo");

        var tags = _tags.Tags.ToDictionary(t => t.Name);
        tags["novo"].Should().Match<Tag>(t => t.Color == GoalColor.Green && t.DeletedAt == null && t.UpdatedAt == now);
        tags["velho"].DeletedAt.Should().Be(now);
        var links = _tags.Links.ToDictionary(l => l.TagName);
        links["velho"].RemovedAt.Should().Be(now);
        links["novo"].Should().Match<GoalTag>(l => l.RemovedAt == null && l.UpdatedAt == now && l.GoalId == goal.Id);
        (await _goals.GetAsync(goal.Id))!.Tags.Should().Equal("novo");
    }

    [Fact]
    public async Task Rename_into_existing_merges_and_keeps_target_color()
    {
        var a = await GoalWith("velho");
        var b = await GoalWith("velho", "estudos");
        await Seed([NewTag("velho", GoalColor.Green, T0.AddDays(-1)), NewTag("estudos", GoalColor.Pink, T0.AddDays(-1))]);

        (await _service.RenameNeedsMergeAsync("velho", "Estudos")).Should().BeTrue();
        _time.Advance(TimeSpan.FromHours(1));
        await _service.RenameAsync("velho", "Estudos");

        _tags.Tags.Single(t => t.Name == "estudos").Should().Match<Tag>(t => t.Color == GoalColor.Pink && t.DeletedAt == null);
        _tags.Tags.Single(t => t.Name == "velho").DeletedAt.Should().NotBeNull();
        (await _goals.GetAsync(a.Id))!.Tags.Should().Equal("estudos");
        (await _goals.GetAsync(b.Id))!.Tags.Should().Equal("estudos");
    }

    [Fact]
    public async Task Renames_are_logged_in_order_for_whoever_reads_from_a_mark()
    {
        await _service.CreateAsync("saúde");
        await _service.CreateAsync("estudos");
        var mark = _service.RenameMark;

        await _service.RenameAsync("saúde", "Bem-estar");
        await _service.RenameAsync("bem-estar", "estudos"); // junção
        await _service.RenameAsync("estudos", " ESTUDOS ");  // mesmo nome: não conta
        await _service.RenameAsync("sumida", "outra");       // não existe: não conta

        var (renames, next) = _service.RenamesSince(mark);
        renames.Should().Equal(new TagRename("saúde", "bem-estar"), new TagRename("bem-estar", "estudos"));
        _service.RenamesSince(next).Renames.Should().BeEmpty();
        next.Should().Be(_service.RenameMark);
    }

    [Fact]
    public async Task Rename_to_same_normalized_name_does_nothing()
    {
        await GoalWith("estudos");
        await Seed([NewTag("estudos", GoalColor.Green, T0)]);
        var writes = _tags.Writes;

        await _service.RenameAsync("estudos", "  ESTUDOS ");

        _tags.Writes.Should().Be(writes);
        (await _service.RenameNeedsMergeAsync("estudos", "ESTUDOS")).Should().BeFalse();
    }

    [Fact]
    public async Task Delete_removes_links_of_active_and_archived_goals_at_same_instant()
    {
        var active = await GoalWith("estudos");
        var archived = await GoalWith("estudos");
        await _goalService.ArchiveAsync(archived.Id);
        await Seed([NewTag("estudos", GoalColor.Green, T0)]);
        _time.Advance(TimeSpan.FromHours(1));
        var now = _time.GetUtcNow();

        await _service.DeleteAsync("Estudos");

        _tags.Tags.Single().DeletedAt.Should().Be(now);
        _tags.Links.Should().HaveCount(2).And.AllSatisfy(l => l.RemovedAt.Should().Be(now));
        (await _goals.GetAsync(active.Id))!.Tags.Should().BeEmpty();
        (await _goals.GetAsync(archived.Id))!.Tags.Should().BeEmpty();
        (await _service.ListAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task List_counts_active_and_archived_separately()
    {
        await GoalWith("estudos", "saúde");
        var archived = await GoalWith("estudos");
        await _goalService.ArchiveAsync(archived.Id);
        await Seed([NewTag("saúde", GoalColor.Pink, T0), NewTag("estudos", GoalColor.Green, T0),
            NewTag("vazia", GoalColor.Amber, T0), NewTag("morta", GoalColor.Amber, T0, T0)]);

        var list = await _service.ListAsync();

        list.Should().Equal(
            new TagSummary("estudos", GoalColor.Green, 1, 1),
            new TagSummary("saúde", GoalColor.Pink, 1, 0),
            new TagSummary("vazia", GoalColor.Amber, 0, 0));
        (await _service.ColorsAsync()).Should().BeEquivalentTo(new Dictionary<string, GoalColor>
        {
            ["estudos"] = GoalColor.Green, ["saúde"] = GoalColor.Pink, ["vazia"] = GoalColor.Amber,
        });
    }

    [Fact]
    public async Task Goal_updated_at_never_changes()
    {
        var goal = await GoalWith("velho");
        await Seed([NewTag("velho", GoalColor.Green, T0)]);
        _time.Advance(TimeSpan.FromHours(1));

        await _service.RenameAsync("velho", "novo");
        await _service.ChangeColorAsync("novo", GoalColor.Pink);
        await _service.DeleteAsync("novo");

        (await _goals.GetAsync(goal.Id))!.UpdatedAt.Should().Be(goal.UpdatedAt);
    }

    /// <summary>Tag excluída em t1 com uma ligação de t0 &lt; t1 (corrida de sincronização): a meta não a mostra.</summary>
    private async Task<Goal> SeedDeletedTagWithHiddenLink()
    {
        var goal = await GoalWith();
        await Seed([NewTag("t", GoalColor.Green, T0.AddHours(1), T0.AddHours(1))], [NewLink(goal.Id, "t", T0)]);
        (await _goals.GetAsync(goal.Id))!.Tags.Should().BeEmpty();
        _time.Advance(TimeSpan.FromHours(2));
        return goal;
    }

    [Fact]
    public async Task Create_deleted_does_not_bring_back_hidden_links()
    {
        var goal = await SeedDeletedTagWithHiddenLink();

        await _service.CreateAsync("t");

        (await _goals.GetAsync(goal.Id))!.Tags.Should().BeEmpty();
        _tags.Links.Single().RemovedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Rename_into_deleted_target_does_not_bring_back_hidden_links()
    {
        var hidden = await SeedDeletedTagWithHiddenLink();
        var moved = await GoalWith("velho");
        await Seed([NewTag("velho", GoalColor.Pink, T0)]);

        await _service.RenameAsync("velho", "t");

        (await _goals.GetAsync(hidden.Id))!.Tags.Should().BeEmpty();
        (await _goals.GetAsync(moved.Id))!.Tags.Should().Equal("t");
    }

    [Fact]
    public async Task Rename_into_deleted_target_takes_the_old_tag_color()
    {
        await Seed([NewTag("t", GoalColor.Amber, T0, deletedAt: T0)]);
        var goal = await GoalWith("velho");
        await Seed([NewTag("velho", GoalColor.Green, T0)]);
        _time.Advance(TimeSpan.FromHours(1));
        var now = _time.GetUtcNow();

        await _service.RenameAsync("velho", "t");

        _tags.Tags.Single(t => t.Name == "t").Should().Be(NewTag("t", GoalColor.Green, now));
        (await _goals.GetAsync(goal.Id))!.Tags.Should().Equal("t");
    }

    [Fact]
    public async Task Rename_to_a_name_with_links_but_no_tag_row_is_newer_than_those_links()
    {
        // A ligação "nova" de outra meta chegou antes da tag, com data à frente do relógio daqui.
        var other = await _goalService.CreateAsync(GoalValidatorTests.Valid());
        var arrived = T0.AddHours(3);
        await Seed(links: [NewLink(other.Id, "nova", arrived)]);
        var goal = await GoalWith("velho");
        await Seed([NewTag("velho", GoalColor.Green, T0)]);
        var instant = arrived.AddMilliseconds(1);

        await _service.RenameAsync("velho", "nova");

        _tags.Tags.Single(t => t.Name == "nova").Should().Be(NewTag("nova", GoalColor.Green, instant));
        _tags.Tags.Single(t => t.Name == "velho").DeletedAt.Should().Be(instant);
        _tags.Links.Single(l => l.GoalId == goal.Id && l.TagName == "nova").UpdatedAt.Should().Be(instant);
        (await _goals.GetAsync(goal.Id))!.Tags.Should().Equal("nova");
        (await _goals.GetAsync(other.Id))!.Tags.Should().Equal("nova");
    }
}

