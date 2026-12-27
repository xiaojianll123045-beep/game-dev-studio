using System;

// Isolated domain stream: no global RNG consumption and no stream positions to serialize.
internal struct DmExposureRandom(ulong origin)
{
    private ulong state = origin;

    private ulong NextWord() => IndustryReplayState.Mix(state = unchecked(state + 0x9e3779b97f4a7c15UL));
    private double NextUnit() => DmExposurePools.Unit(NextWord());
    private double PositiveUnit() => 1 - NextUnit();

    internal long Below(long exclusive)
    {
        if (exclusive <= 1) return 0;
        ulong bound = (ulong)exclusive;
        ulong threshold = unchecked(0UL - bound) % bound;
        ulong value;
        do { value = NextWord(); } while (value < threshold);
        return (long)(value % bound);
    }

    internal long Binomial(long count, double probability)
    {
        if (count <= 0 || probability <= 0) return 0;
        if (probability >= 1) return count;
        if (probability > 0.5) return count - Binomial(count, 1 - probability);
        if (count * probability < 24)
        {
            // Jump between successes using geometric interarrival times.
            double rate = -double.LogP1(-probability);
            long successes = 0;
            while (count > 0)
            {
                double skip = Math.Floor(-Math.Log(PositiveUnit()) / rate);
                if (skip >= count) break;
                count -= (long)skip + 1;
                successes++;
            }
            return successes;
        }

        // Condition on the middle order statistic X of n uniform draws.
        // X ~ Beta(k,n-k+1). The remaining trials lie uniformly on either side of X.
        long k = count / 2 + 1;
        double left = Gamma(k), right = Gamma(count - k + 1);
        double x = left / (left + right);
        return x > probability
            ? Binomial(k - 1, probability / x)
            : k + Binomial(count - k, (probability - x) / (1 - x));
    }

    // Marsaglia–Tsang for shape >= 1, which holds for both order-statistic parameters.
    private double Gamma(double shape)
    {
        double d = shape - 1.0 / 3;
        double c = 1 / Math.Sqrt(9 * d);
        while (true)
        {
            double normal = Math.Sqrt(-2 * Math.Log(PositiveUnit())) * Math.Cos(2 * Math.PI * NextUnit());
            double z = 1 + c * normal;
            if (z <= 0) continue;
            double cube = z * z * z;
            double uniform = PositiveUnit();
            double square = normal * normal;
            if (uniform < 1 - 0.0331 * square * square || Math.Log(uniform) < 0.5 * square + d * (1 - cube + Math.Log(cube)))
                return d * cube;
        }
    }
}
