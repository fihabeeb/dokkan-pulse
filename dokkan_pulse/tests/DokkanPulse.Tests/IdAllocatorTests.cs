using DokkanPulse.Core;

namespace DokkanPulse.Tests;

public class IdAllocatorTests
{
    [Theory]
    [InlineData(0, 123456)]
    [InlineData(1, 1123456)]
    [InlineData(2, 2123456)]
    [InlineData(3, 3123456)]
    [InlineData(9, 9123456)]
    [InlineData(10, 10123456)]   // prefix keeps counting past 9
    [InlineData(11, 11123456)]
    [InlineData(123, 123123456)]
    public void Ids_follow_the_mod_scheme(int index, long expected)
    {
        Assert.Equal(expected, IdAllocator.IdFor(123456, index));
        Assert.True(IdAllocator.TryGetIndex(expected, 123456, out var back));
        Assert.Equal(index, back);
    }

    [Theory]
    [InlineData(123457)]        // different mod
    [InlineData(23456)]         // shorter
    [InlineData(1123457)]
    [InlineData(77793057)]
    [InlineData(0)]
    [InlineData(-1123456)]
    public void Other_ids_are_not_rows_of_the_mod(long id)
    {
        Assert.False(IdAllocator.BelongsTo(id, 123456));
    }

    [Fact]
    public void Next_index_is_after_the_highest_row_and_gaps_are_not_reused()
    {
        long[] ids = [123456, 2123456, 5123456, 999999, 7654321];
        Assert.Equal(6, IdAllocator.NextIndex(ids, 123456));
        Assert.Equal(6123456, IdAllocator.NextId(ids, 123456));
        Assert.Equal(0, IdAllocator.NextIndex([], 123456));
        Assert.Equal(123456, IdAllocator.NextId([1, 2, 3], 123456));
    }

    [Theory]
    [InlineData("123456", null)]
    [InlineData(" 654321 ", null)]
    [InlineData("", "Enter a mod ID.")]
    [InlineData("12345", "The mod ID must be 6 digits (got 5).")]
    [InlineData("7793057", "The mod ID must be 6 digits (got 7).")]
    [InlineData("012345", "The mod ID can't start with 0.")]
    [InlineData("12a456", "The mod ID must be digits only.")]
    [InlineData("-12345", "The mod ID must be digits only.")]
    public void New_mod_ids_must_be_six_digits(string text, string? error)
    {
        Assert.Equal(error, IdAllocator.ValidateNewModId(text, out var id));
        if (error == null) Assert.True(IdAllocator.IsValidNewModId(id));
    }

    [Fact]
    public void Bad_arguments_throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => IdAllocator.IdFor(123456, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => IdAllocator.IdFor(0, 1));
        Assert.Throws<OverflowException>(() => IdAllocator.IdFor(999_999_999_999, int.MaxValue)); // 22 digits
    }
}

/// <summary>Checks the scheme against the real data, read from a copy of mine 2.sqlite.</summary>
public class IdAllocatorDbTests(PatchDbCopyFixture db) : IClassFixture<PatchDbCopyFixture>
{
    [Fact]
    public void Mod_137942_has_18_ids_matching_the_db()
    {
        var expected = Enumerable.Range(0, 18).Select(i => IdAllocator.IdFor(137942, i)).ToList();

        Assert.Equal(137942, expected[0]);
        Assert.Equal(17137942, expected[^1]);
        Assert.Equal(expected, db.PassiveIds.Where(id => IdAllocator.BelongsTo(id, 137942)).Order());
        Assert.Equal(expected, db.RelationIds.Where(id => IdAllocator.BelongsTo(id, 137942)).Order());
        Assert.Equal(18137942, IdAllocator.NextId(db.PassiveIds, 137942));
    }

    [Fact]
    public void Seven_digit_mod_follows_the_same_scheme()
    {
        var rows = db.PassiveIds.Where(id => IdAllocator.BelongsTo(id, 7793057)).Order().ToList();
        Assert.Equal(7793057, rows[0]);
        Assert.Contains(17793057, rows);
        Assert.Contains(157793057, rows);
        Assert.Equal(rows.Count, rows.Select(id => { IdAllocator.TryGetIndex(id, 7793057, out var i); return i; }).Distinct().Count());
    }

    [Fact]
    public void Condition_ids_of_mod_154976_follow_the_scheme()
    {
        var expected = Enumerable.Range(0, 5).Select(i => IdAllocator.IdFor(154976, i));
        Assert.Equal(expected, db.CausalityIds.Where(id => IdAllocator.BelongsTo(id, 154976)).Order());
        Assert.Equal(5154976, IdAllocator.NextId(db.CausalityIds, 154976));
    }

    [Fact]
    public void A_new_mod_id_clashing_with_old_7_digit_rows_is_reported()
    {
        // New 6-digit mod 793057 would make row 7 = 7793057, an existing old mod's row.
        var all = db.PassiveIds.Concat(db.RelationIds).Concat(db.SetIds).Concat(db.CausalityIds);
        var conflicts = IdAllocator.Conflicts(793057, all);
        Assert.Contains(7793057, conflicts);
        Assert.Contains(17793057, conflicts);
    }

    [Fact]
    public void An_unused_mod_id_has_no_conflicts()
    {
        var all = db.PassiveIds.Concat(db.RelationIds).Concat(db.SetIds).Concat(db.CausalityIds);
        Assert.Empty(IdAllocator.Conflicts(123456, all));
        Assert.NotEmpty(IdAllocator.Conflicts(137942, all));
    }
}
