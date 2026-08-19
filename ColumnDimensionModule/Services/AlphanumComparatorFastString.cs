namespace ColumnDimensionModule.Services;

/// <summary>Естественная сортировка строк с цифрами: «1», «2», «10» — числовой порядок, а не лексический.</summary>
public sealed class AlphanumComparatorFastString : IComparer<string>
{
    public int Compare(string? s1, string? s2)
    {
        if (s1 is null || s2 is null)
        {
            return 0;
        }

        int index1 = 0;
        int index2 = 0;

        while (index1 < s1.Length && index2 < s2.Length)
        {
            string chunk1 = NextChunk(s1, ref index1);
            string chunk2 = NextChunk(s2, ref index2);

            int comparison = char.IsDigit(chunk1[0]) && char.IsDigit(chunk2[0])
                ? int.Parse(chunk1).CompareTo(int.Parse(chunk2))
                : string.Compare(chunk1, chunk2, StringComparison.Ordinal);

            if (comparison != 0)
            {
                return comparison;
            }
        }

        return s1.Length - s2.Length;
    }

    /// <summary>Вырезает из строки подряд идущие символы одного типа (цифра/не цифра), продвигая индекс.</summary>
    private static string NextChunk(string value, ref int start)
    {
        int end = start + 1;
        while (end < value.Length && char.IsDigit(value[end]) == char.IsDigit(value[start]))
        {
            end++;
        }

        string chunk = value[start..end];
        start = end;
        return chunk;
    }
}
