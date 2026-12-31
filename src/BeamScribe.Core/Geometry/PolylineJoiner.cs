namespace BeamScribe.Core.Geometry;

internal static class PolylineJoiner
{
    /// <summary>
    /// Joins open polylines whose endpoints are within toleranceMm into continuous or closed polylines.
    /// Closed polylines pass through unchanged.
    /// </summary>
    public static List<Polyline2D> AutoJoinOpenPolylines(IEnumerable<Polyline2D> input, double toleranceMm = 0.01)
    {
        var result = new List<Polyline2D>();
        var open = new List<List<Point2D>>();

        foreach (var poly in input)
        {
            if (poly.Points.Count < 2) continue;
            if (poly.IsClosed)
            {
                result.Add(poly.Clone());
            }
            else
            {
                open.Add([.. poly.Points]);
            }
        }

        double tolSq = toleranceMm * toleranceMm;

        while (open.Count > 0)
        {
            var chain = open[0];
            open.RemoveAt(0);

            bool merged = true;
            while (merged)
            {
                merged = false;
                for (int i = 0; i < open.Count; i++)
                {
                    var cand = open[i];
                    var chainStart = chain[0];
                    var chainEnd = chain[^1];
                    var candStart = cand[0];
                    var candEnd = cand[^1];

                    if (chainEnd.DistanceSquaredTo(candStart) <= tolSq)
                    {
                        chain.AddRange(cand.Skip(1));
                        open.RemoveAt(i);
                        merged = true;
                        break;
                    }
                    if (chainEnd.DistanceSquaredTo(candEnd) <= tolSq)
                    {
                        cand.Reverse();
                        chain.AddRange(cand.Skip(1));
                        open.RemoveAt(i);
                        merged = true;
                        break;
                    }
                    if (chainStart.DistanceSquaredTo(candEnd) <= tolSq)
                    {
                        chain.InsertRange(0, cand.Take(cand.Count - 1));
                        open.RemoveAt(i);
                        merged = true;
                        break;
                    }
                    if (chainStart.DistanceSquaredTo(candStart) <= tolSq)
                    {
                        cand.Reverse();
                        chain.InsertRange(0, cand.Take(cand.Count - 1));
                        open.RemoveAt(i);
                        merged = true;
                        break;
                    }
                }
            }

            bool isClosed = chain.Count >= 3 && chain[0].DistanceSquaredTo(chain[^1]) <= tolSq;
            if (isClosed)
            {
                chain.RemoveAt(chain.Count - 1);
            }

            if (chain.Count >= (isClosed ? 3 : 2))
            {
                result.Add(new Polyline2D(chain, isClosed));
            }
        }

        return result;
    }
}
