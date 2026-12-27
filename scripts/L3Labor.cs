using System;

public sealed partial class L3World
{
    private void ResizeLabor(L3Region region, long target)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(target);
        long employed = 0;
        foreach (L3Bucket bucket in region.Buckets)
            employed = checked(employed + bucket.Staff);

        // An increase or a cut within the idle pool does not affect employers.
        if (target >= employed)
        {
            region.FreeWorkers = target - employed;
            return;
        }

        region.FreeWorkers = 0;
        long cumulativeStaff = 0;
        long allocated = 0;
        foreach (L3Bucket bucket in region.Buckets)
        {
            long staff = bucket.Staff;
            cumulativeStaff += staff;
            // Round cumulative quotas so each bucket is within one worker of its share
            // and the last quota lands exactly on the regional target.
            long quota = (long)(((Int128)cumulativeStaff * target + employed / 2) / employed);
            long retainedStaff = quota - allocated;
            allocated = quota;
            if (retainedStaff == staff)
                continue;

            long count = bucket.Count;
            long retainedFirms = retainedStaff == 0 || count == 0 ? 0 :
                Math.Clamp((long)((Int128)count * retainedStaff / staff), 1, Math.Min(count, retainedStaff));
            long retired = count - retainedFirms;
            if (retired > 0)
            {
                // Liquidate exiting firms at their share of pooled cash. The full balance
                // is due when the last firm exits, including any fractional remainder.
                decimal remainingCash = retainedFirms == 0 ? 0m :
                    bucket.Cash - L3RoundDown(bucket.Cash * (retired / (decimal)count));
                region.Savings += bucket.Cash - remainingCash;
                bucket.Cash = remainingCash;
                Retire(bucket, retired);
            }

            bucket.Staff = retainedStaff;
            bucket.Capacity = L3RoundDown(bucket.Capacity * (retainedStaff / (decimal)staff));
            if (retainedFirms == 0)
                bucket.Revenue = bucket.Payroll = bucket.Purchases = 0m;
        }
        region.Buckets.RemoveAll(bucket => bucket.IsIndividual && bucket.Count == 0);
    }
}
