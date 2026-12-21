using RevitUtils.Helpers;
using Xunit;

namespace OtherModules.Tests;

public class LinkRulesTests
{
    [Fact]
    public void SelectRepeatsKeepsTheFirstOfEachSet()
    {
        IReadOnlyList<string> repeats = LinkRules.SelectRepeats(["a", "b", "A", "c", "a", "B"],
            (kept, next) => string.Equals(kept, next, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(["A", "a", "B"], repeats);
    }

    [Fact]
    public void SelectKeepersEmptyDoesNotReadOrDelete()
    {
        IReadOnlyList<int> keepers = LinkRules.SelectKeepers(0,
            _ => throw new InvalidOperationException("Unexpected name read"),
            _ => throw new InvalidOperationException("Unexpected loaded read"),
            (_, _) => throw new InvalidOperationException("Unexpected delete"));

        Assert.Empty(keepers);
    }

    [Fact]
    public void SelectKeepersUniqueNamesPreserveCaseSpacesAndSkipInvalid()
    {
        string?[] names = ["A", "a", "A ", null, "B"];
        var reads = new List<int>();
        string? ReadName(int index)
        {
            reads.Add(index);
            return names[index];
        }

        IReadOnlyList<int> keepers = LinkRules.SelectKeepers(names.Length, ReadName,
            _ => throw new InvalidOperationException("Unique name loaded read"),
            (_, _) => throw new InvalidOperationException("Unique name delete"));

        Assert.Equal([0, 1, 2, 4], keepers.OrderBy(index => index));
        Assert.Equal([0, 1, 2, 3, 4], reads);
    }

    [Theory]
    [InlineData(false, false, false, 0, "delete:1:DuplicateName")]
    [InlineData(false, false, true, 0, "delete:1:DuplicateName")]
    [InlineData(true, true, false, 0, "delete:1:DuplicateName")]
    [InlineData(true, true, true, 0, "delete:1:DuplicateName")]
    [InlineData(true, false, false, 0, "delete:1:DuplicateName")]
    [InlineData(true, false, true, 0, "delete:1:DuplicateName")]
    [InlineData(false, true, false, 0, "delete:0:ReplacedByLoadedCopy")]
    [InlineData(false, true, true, 1, "delete:0:ReplacedByLoadedCopy")]
    public void SelectKeepersDuplicateUsesActualDeleteResult(bool keeperLoaded, bool currentLoaded, bool deleteSucceeded, int expectedKeeper, string expectedDelete)
    {
        bool[] loaded = [keeperLoaded, currentLoaded];
        var calls = new List<string>();
        string? ReadName(int index)
        {
            calls.Add($"name:{index}");
            return "A";
        }
        bool IsLoaded(int index)
        {
            calls.Add($"loaded:{index}");
            return loaded[index];
        }
        bool Delete(int index, LinkRemovalReason reason)
        {
            calls.Add($"delete:{index}:{reason}");
            return deleteSucceeded;
        }

        IReadOnlyList<int> keepers = LinkRules.SelectKeepers(2, ReadName, IsLoaded, Delete);

        Assert.Equal([expectedKeeper], keepers);
        Assert.Equal(["name:0", "name:1", "loaded:1", "loaded:0", expectedDelete], calls);
    }

    [Theory]
    [InlineData(true, true, 1, "delete:2:DuplicateName", "loaded:1")]
    [InlineData(false, true, 2, "delete:0:ReplacedByLoadedCopy", "loaded:0")]
    [InlineData(false, false, 0, "delete:0:ReplacedByLoadedCopy", "loaded:0")]
    public void SelectKeepersThreeCopiesKeepOnlySuccessfulReplacement(bool firstDeleted, bool secondDeleted, int expectedKeeper, string secondDelete, string lastKeeperRead)
    {
        bool[] loaded = [false, true, true];
        var outcomes = new Queue<bool>([firstDeleted, secondDeleted]);
        var calls = new List<string>();
        string? ReadName(int index)
        {
            calls.Add($"name:{index}");
            return "A";
        }
        bool IsLoaded(int index)
        {
            calls.Add($"loaded:{index}");
            return loaded[index];
        }
        bool Delete(int index, LinkRemovalReason reason)
        {
            calls.Add($"delete:{index}:{reason}");
            return outcomes.Dequeue();
        }

        IReadOnlyList<int> keepers = LinkRules.SelectKeepers(3, ReadName, IsLoaded, Delete);

        Assert.Equal([expectedKeeper], keepers);
        Assert.Equal(["name:0", "name:1", "loaded:1", "loaded:0", "delete:0:ReplacedByLoadedCopy",
            "name:2", "loaded:2", lastKeeperRead, secondDelete], calls);
        Assert.Empty(outcomes);
    }

    [Fact]
    public void SelectKeepersReadsLaterValidityAfterDelete()
    {
        bool lastIsValid = true;
        var calls = new List<string>();
        string? ReadName(int index)
        {
            calls.Add($"name:{index}");
            return index == 2 && !lastIsValid ? null : "A";
        }
        bool IsLoaded(int index)
        {
            calls.Add($"loaded:{index}");
            return true;
        }
        bool Delete(int index, LinkRemovalReason reason)
        {
            calls.Add($"delete:{index}:{reason}");
            lastIsValid = false;
            return true;
        }

        IReadOnlyList<int> keepers = LinkRules.SelectKeepers(3, ReadName, IsLoaded, Delete);

        Assert.Equal([0], keepers);
        Assert.Equal(["name:0", "name:1", "loaded:1", "loaded:0", "delete:1:DuplicateName", "name:2"], calls);
    }


    [Theory]
    [InlineData("ARC", true, "NotRead", "", "loaded")]
    [InlineData("ARC", true, "Invalid", "ELE", "loaded")]
    [InlineData("ARC", true, "Missing", "ELE", "loaded")]
    [InlineData("ARC", true, "Available", "ARC", "loaded")]
    [InlineData("str", true, "Available", "ARC", "loaded")]
    [InlineData("STR", false, "Missing", "", "no file reference object")]
    [InlineData("STR", true, "Missing", "", "no file reference object")]
    [InlineData("STR", true, "Available", "ELE", "loaded, section ELE")]
    [InlineData("STR", true, "Available", "STR", "loaded, section STR")]
    public void ApplyLinkRuleKeepsWithoutDeleting(string activeSection, bool loaded, string reference, string section, string expectedKeep)
    {
        var referenceState = Enum.Parse<LinkReferenceState>(reference);
        var link = new LinkState(loaded, referenceState, section);

        LinkRuleResult result = LinkRules.ApplyLinkRule(activeSection, link,
            (_, _) => throw new InvalidOperationException("Kept link deleted"));

        Assert.Equal(expectedKeep, result.KeepReason);
        Assert.Null(result.Warning);
    }

    [Theory]
    [InlineData("ARC", false, "NotRead", "", "not loaded")]
    [InlineData("ARC", false, "Invalid", "ELE", "not loaded")]
    [InlineData("ARC", false, "Missing", "ELE", "not loaded")]
    [InlineData("ARC", false, "Available", "ARC", "not loaded")]
    [InlineData("str", false, "Available", "ARC", "not loaded")]
    [InlineData("STR", false, "Available", "ELE", "not loaded, section ELE")]
    [InlineData("STR", false, "Available", "STR", "not loaded, section STR")]
    public void ApplyLinkRuleUnloadedNeverWarns(string activeSection, bool loaded, string reference, string section, string expectedReason)
    {
        var referenceState = Enum.Parse<LinkReferenceState>(reference);
        var link = new LinkState(loaded, referenceState, section);

        foreach (bool succeeded in new[] { false, true })
        {
            var calls = new List<(LinkRemovalReason Reason, string Text)>();
            LinkDeleteResult Delete(LinkRemovalReason reason, string text)
            {
                calls.Add((reason, text));
                return new LinkDeleteResult(succeeded, "fixture");
            }

            LinkRuleResult result = LinkRules.ApplyLinkRule(activeSection, link, Delete);

            Assert.Equal([(LinkRemovalReason.Unloaded, expectedReason)], calls);
            Assert.Null(result.KeepReason);
            Assert.Null(result.Warning);
        }
    }

    [Theory]
    [InlineData("ARC", true, "loaded, section ARC (STR keeps STR and ELE only)")]
    [InlineData("ARC", false, "not loaded, section ARC")]
    [InlineData("ele", true, "loaded, section ele (STR keeps STR and ELE only)")]
    [InlineData("ele", false, "not loaded, section ele")]
    [InlineData("ELE ", true, "loaded, section ELE  (STR keeps STR and ELE only)")]
    [InlineData("ELE ", false, "not loaded, section ELE ")]
    public void ApplyLinkRuleStrExcludesOtherSectionsWithoutWarning(string section, bool loaded, string expectedReason)
    {
        var link = new LinkState(loaded, LinkReferenceState.Available, section);

        foreach (bool succeeded in new[] { false, true })
        {
            var calls = new List<(LinkRemovalReason Reason, string Text)>();
            LinkDeleteResult Delete(LinkRemovalReason reason, string text)
            {
                calls.Add((reason, text));
                return new LinkDeleteResult(succeeded, "fixture");
            }

            LinkRuleResult result = LinkRules.ApplyLinkRule("STR", link, Delete);

            Assert.Equal([(LinkRemovalReason.ExcludedSection, expectedReason)], calls);
            Assert.Null(result.KeepReason);
            Assert.Null(result.Warning);
        }
    }

    [Theory]
    [InlineData(true, false, "Удалена недействительная связь 'fixture'")]
    [InlineData(true, true, "Удалена недействительная связь 'fixture'")]
    [InlineData(false, false, "Недействительная связь 'fixture' — удалить не удалось")]
    [InlineData(false, true, "Недействительная связь 'fixture' — удалить не удалось")]
    public void ApplyLinkRuleInvalidWarnsUsingCapturedNameAndDeleteOutcome(bool succeeded, bool loaded, string expectedWarning)
    {
        var calls = new List<(LinkRemovalReason Reason, string Text)>();
        var link = new LinkState(loaded, LinkReferenceState.Invalid, "ELE");
        LinkDeleteResult Delete(LinkRemovalReason reason, string text)
        {
            calls.Add((reason, text));
            return new LinkDeleteResult(succeeded, "fixture");
        }

        LinkRuleResult result = LinkRules.ApplyLinkRule("STR", link, Delete);

        Assert.Equal([(LinkRemovalReason.Invalid, "invalid link, no file reference")], calls);
        Assert.Null(result.KeepReason);
        Assert.Equal(expectedWarning, result.Warning);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyLinkRuleStrNotReadThrowsBeforeDelete(bool loaded)
    {
        var link = new LinkState(loaded, LinkReferenceState.NotRead, "ELE");
        bool deleted = false;
        LinkDeleteResult Delete(LinkRemovalReason reason, string text)
        {
            deleted = true;
            return new LinkDeleteResult(true, "fixture");
        }

        Assert.Throws<InvalidOperationException>(() => LinkRules.ApplyLinkRule("STR", link, Delete));
        Assert.False(deleted);
    }

    [Fact]
    public void FailedReplacementsOnlyApplySectionRuleToOriginalKeeper()
    {
        bool[] loaded = [false, true, true];
        var dedupeCalls = new List<(int Index, LinkRemovalReason Reason)>();
        bool DeleteDuplicate(int index, LinkRemovalReason reason)
        {
            dedupeCalls.Add((index, reason));
            return false;
        }
        IReadOnlyList<int> keepers = LinkRules.SelectKeepers(3, _ => "A", index => loaded[index], DeleteDuplicate);
        var processed = new List<int>();
        var ruleCalls = new List<(int Index, LinkRemovalReason Reason, string Text)>();

        foreach (int index in keepers)
        {
            processed.Add(index);
            var state = new LinkState(loaded[index], LinkReferenceState.Available, "ARC");
            LinkDeleteResult DeleteForRule(LinkRemovalReason reason, string text)
            {
                ruleCalls.Add((index, reason, text));
                return new LinkDeleteResult(true, "A");
            }
            LinkRuleResult result = LinkRules.ApplyLinkRule("STR", state, DeleteForRule);
            Assert.Null(result.KeepReason);
            Assert.Null(result.Warning);
        }

        Assert.Equal([(0, LinkRemovalReason.ReplacedByLoadedCopy), (0, LinkRemovalReason.ReplacedByLoadedCopy)], dedupeCalls);
        Assert.Equal([0], processed);
        Assert.Equal([(0, LinkRemovalReason.ExcludedSection, "not loaded, section ARC")], ruleCalls);
    }
}
