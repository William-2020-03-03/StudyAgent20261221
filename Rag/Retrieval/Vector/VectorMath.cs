internal static class VectorMath
{
    public static double CosineSimilarity(double[] a, double[] b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Length == 0 || a.Length != b.Length)
        {
            throw new ArgumentException("两个向量必须非空且维度相同。");
        }

        double dotProduct = 0;
        double sumSquaresA = 0;
        double sumSquaresB = 0;

        // 一次遍历，同时计算分子和分母需要的三个和。
        for (int i = 0; i < a.Length; i++)
        {
            dotProduct += a[i] * b[i];
            sumSquaresA += a[i] * a[i];
            sumSquaresB += b[i] * b[i];
        }

        double lengthA = Math.Sqrt(sumSquaresA);
        double lengthB = Math.Sqrt(sumSquaresB);
        if (lengthA == 0 || lengthB == 0)
        {
            throw new ArgumentException("零向量没有方向，无法计算余弦相似度。");
        }

        double similarity = dotProduct / (lengthA * lengthB);
        if (!double.IsFinite(similarity))
        {
            throw new ArgumentException("向量包含无效数值，或计算超出了 double 的范围。");
        }

        // 浮点舍入可能使结果略微超出 [-1, 1]。
        return Math.Clamp(similarity, -1.0, 1.0);
    }
}
