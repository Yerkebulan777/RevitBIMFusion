namespace RevitUtils.Helpers;

internal enum LinkRemovalReason { DuplicateName, ReplacedByLoadedCopy, ExcludedSection, Unloaded, Invalid }
internal enum LinkReferenceState { NotRead, Invalid, Missing, Available }
internal readonly record struct LinkState(bool IsLoaded, LinkReferenceState ReferenceState, string SectionName);
internal readonly record struct LinkDeleteResult(bool Succeeded, string Name);
internal readonly record struct LinkRuleResult(string? KeepReason, string? Warning);

internal static class LinkRules
{
    internal static IReadOnlyList<int> SelectKeepers(int count, Func<int, string?> readValidName, Func<int, bool> isLoaded, Func<int, LinkRemovalReason, bool> tryDelete)
    {
        Dictionary<string, int> keepersByName = new(10);

        for (int index = 0; index < count; index++)
        {
            string? name = readValidName(index);

            if (name is null)
            {
                continue;
            }

            if (!keepersByName.TryGetValue(name, out int keeperIndex))
            {
                keepersByName[name] = index;
                continue;
            }

            bool currentLoaded = isLoaded(index);
            bool keeperLoaded = isLoaded(keeperIndex);

            if (currentLoaded && !keeperLoaded)
            {
                if (tryDelete(keeperIndex, LinkRemovalReason.ReplacedByLoadedCopy))
                {
                    keepersByName[name] = index;
                }
            }
            else
            {
                _ = tryDelete(index, LinkRemovalReason.DuplicateName);
            }
        }

        return [.. keepersByName.Values];
    }


    /// <summary>Items that repeat an earlier one. The first of each set stays, so put what must stay first.</summary>
    internal static IReadOnlyList<T> SelectRepeats<T>(IEnumerable<T> items, Func<T, T, bool> isSame)
    {
        List<T> kept = [];
        List<T> repeats = [];
        foreach (T item in items)
        {
            (kept.Exists(first => isSame(first, item)) ? repeats : kept).Add(item);
        }

        return repeats;
    }


    internal static LinkRuleResult ApplyLinkRule(string activeSection, LinkState link, Func<LinkRemovalReason, string, LinkDeleteResult> tryDelete)
    {
        LinkRemovalReason removalReason;
        string reason;

        if (activeSection != "STR")
        {
            if (link.IsLoaded)
            {
                return new LinkRuleResult("loaded", null);
            }

            removalReason = LinkRemovalReason.Unloaded;
            reason = "not loaded";
        }
        else if (link.ReferenceState == LinkReferenceState.NotRead)
        {
            throw new InvalidOperationException("STR link reference must be read before applying rules");
        }
        else if (link.ReferenceState == LinkReferenceState.Invalid)
        {
            removalReason = LinkRemovalReason.Invalid;
            reason = "invalid link, no file reference";
        }
        else if (link.ReferenceState == LinkReferenceState.Missing)
        {
            return new LinkRuleResult("no file reference object", null);
        }
        else if (link.SectionName is not ("STR" or "ELE"))
        {
            removalReason = LinkRemovalReason.ExcludedSection;
            reason = link.IsLoaded
                ? $"loaded, section {link.SectionName} (STR keeps STR and ELE only)"
                : $"not loaded, section {link.SectionName}";
        }
        else if (link.IsLoaded)
        {
            return new LinkRuleResult($"loaded, section {link.SectionName}", null);
        }
        else
        {
            removalReason = LinkRemovalReason.Unloaded;
            reason = $"not loaded, section {link.SectionName}";
        }

        LinkDeleteResult deleted = tryDelete(removalReason, reason);
        string? warning = null;

        if (removalReason == LinkRemovalReason.Invalid)
        {
            warning = deleted.Succeeded
                ? $"Удалена недействительная связь '{deleted.Name}'"
                : $"Недействительная связь '{deleted.Name}' — удалить не удалось";
        }

        return new LinkRuleResult(null, warning);
    }
}
