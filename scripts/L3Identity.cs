using System;
using System.Collections.Generic;

public sealed partial class L3World
{
    internal void AddBatch(L3Bucket bucket, long count, int month, string source)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count == 0)
            return;
        if (bucket.IsIndividual)
            throw new InvalidOperationException("An individual bucket cannot receive a batch.");

        long nextId = checked(NextId + count);
        long bucketCount = checked(bucket.Count + count);
        bucket.Segments.Add(new L3Segment(NextId, count, month, source));
        bucket.Count = bucketCount;
        NextId = nextId;
    }

    internal void Retire(L3Bucket bucket, long count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, bucket.Count);
        if (count == 0)
            return;

        // Retire the newest remaining IDs. The global high-water mark only advances.
        int last = bucket.Segments.Count - 1;
        long remaining = count;
        while (last >= 0 && remaining >= bucket.Segments[last].Count)
        {
            remaining -= bucket.Segments[last].Count;
            last--;
        }

        if (remaining > 0)
        {
            if (last < 0)
                throw new InvalidOperationException("Bucket count exceeds its ID segments.");

            L3Segment segment = bucket.Segments[last];
            bucket.Segments[last] = segment with { Count = segment.Count - remaining };
        }

        int firstRemoved = last + 1;
        bucket.Segments.RemoveRange(firstRemoved, bucket.Segments.Count - firstRemoved);
        bucket.Count -= count;
    }

    internal bool TryLocate(long id, out L3Region region, out L3Bucket bucket, out L3Segment segment)
    {
        if (id > 0 && id < NextId)
        {
            foreach (L3Region candidateRegion in Regions)
            {
                foreach (L3Bucket candidateBucket in candidateRegion.Buckets)
                {
                    int index = FindSegment(candidateBucket.Segments, id);
                    if (index < 0)
                        continue;

                    region = candidateRegion;
                    bucket = candidateBucket;
                    segment = bucket.Segments[index];
                    return true;
                }
            }
        }

        region = null;
        bucket = null;
        segment = null;
        return false;
    }

    internal L3Bucket TryPromote(string regionId, string sector, long id)
    {
        if (!TryLocate(id, out L3Region region, out L3Bucket bucket, out L3Segment segment)
            || region.Id != regionId || bucket.Sector != sector)
            return null;
        if (bucket.IsIndividual)
            return bucket;

        int index = FindSegment(bucket.Segments, id);
        long before = id - segment.First;
        long after = segment.Count - before - 1;
        long count = bucket.Count;
        var individual = new L3Bucket
        {
            Sector = sector,
            IsIndividual = true,
            Count = 1,
            Staff = bucket.Staff / count,
            Cash = L3IndividualShare(bucket.Cash, count),
            Revenue = L3IndividualShare(bucket.Revenue, count),
            Payroll = L3IndividualShare(bucket.Payroll, count),
            Purchases = L3IndividualShare(bucket.Purchases, count),
            Capacity = L3IndividualShare(bucket.Capacity, count)
        };
        individual.Segments.Add(segment with { First = id, Count = 1 });

        if (before == 0 && after == 0)
            bucket.Segments.RemoveAt(index);
        else if (before == 0)
            bucket.Segments[index] = segment with { First = id + 1, Count = after };
        else
        {
            if (after > 0)
                bucket.Segments.Insert(index + 1, segment with { First = id + 1, Count = after });
            bucket.Segments[index] = segment with { Count = before };
        }

        bucket.Count--;
        bucket.Staff -= individual.Staff;
        bucket.Cash -= individual.Cash;
        bucket.Revenue -= individual.Revenue;
        bucket.Payroll -= individual.Payroll;
        bucket.Purchases -= individual.Purchases;
        bucket.Capacity -= individual.Capacity;
        region.Buckets.Add(individual);
        return individual;
    }

    internal bool TryDemote(string regionId, string sector, long id)
    {
        if (!TryLocate(id, out L3Region region, out L3Bucket individual, out L3Segment segment)
            || region.Id != regionId || individual.Sector != sector || !individual.IsIndividual)
            return false;

        L3Bucket bucket = region.Buckets.Find(candidate => candidate.Sector == sector && !candidate.IsIndividual);
        if (bucket == null)
        {
            individual.IsIndividual = false;
            return true;
        }

        long count = checked(bucket.Count + 1);
        long staff = checked(bucket.Staff + individual.Staff);
        decimal cash = bucket.Cash + individual.Cash;
        decimal revenue = bucket.Revenue + individual.Revenue;
        decimal payroll = bucket.Payroll + individual.Payroll;
        decimal purchases = bucket.Purchases + individual.Purchases;
        decimal capacity = bucket.Capacity + individual.Capacity;

        // Keep the carved ID as its own segment, at its original position among the live IDs.
        int index = FindSegment(bucket.Segments, id);
        bucket.Segments.Insert(~index, segment);
        bucket.Count = count;
        bucket.Staff = staff;
        bucket.Cash = cash;
        bucket.Revenue = revenue;
        bucket.Payroll = payroll;
        bucket.Purchases = purchases;
        bucket.Capacity = capacity;
        region.Buckets.Remove(individual);
        return true;
    }

    private static decimal L3IndividualShare(decimal total, long count)
    {
        // Attribute only the portion that the pooled balance can represent as a debit.
        decimal remaining = total - total / count;
        return total - remaining;
    }

    private static int FindSegment(List<L3Segment> segments, long id)
    {
        int low = 0;
        int high = segments.Count - 1;
        while (low <= high)
        {
            int index = low + (high - low) / 2;
            L3Segment segment = segments[index];
            if (id < segment.First)
                high = index - 1;
            else if (id - segment.First >= segment.Count)
                low = index + 1;
            else
                return index;
        }

        return ~low;
    }
}
