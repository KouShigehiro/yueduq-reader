namespace YueDuq.Core.Utils;

/// <summary>自然排序比较器：数字段按数值比较（“第2话” &lt; “第10话”）。</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            char cx = x[i], cy = y[j];
            if (char.IsDigit(cx) && char.IsDigit(cy))
            {
                // 比较完整数字段
                int si = i, sj = j;
                while (i < x.Length && char.IsDigit(x[i])) i++;
                while (j < y.Length && char.IsDigit(y[j])) j++;

                var nx = x.AsSpan(si, i - si);
                var ny = y.AsSpan(sj, j - sj);

                // 跳过前导零
                while (nx.Length > 1 && nx[0] == '0') nx = nx[1..];
                while (ny.Length > 1 && ny[0] == '0') ny = ny[1..];

                if (nx.Length != ny.Length)
                {
                    return nx.Length - ny.Length;
                }

                int cmp = nx.SequenceCompareTo(ny);
                if (cmp != 0) return cmp;
            }
            else
            {
                int cmp = char.ToUpperInvariant(cx).CompareTo(char.ToUpperInvariant(cy));
                if (cmp != 0) return cmp;
                i++;
                j++;
            }
        }

        return (x.Length - i) - (y.Length - j);
    }
}
