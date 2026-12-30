using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    private PathResult UpdateBFSPath(IRobustRandom random, BFSPathRequest request)
    {
        if (request.Task.IsCanceled)
        {
            return PathResult.NoPath;
        }

        // SCM-start
        DebugTools.Assert(!request.Task.IsCompleted);
        var startNode = GetPoly(request.Start);
        if (startNode == null)
            return PathResult.NoPath;

        var search = BeginSearch(request, startNode);
        if (search == null)
            return PathResult.NoPath;

        search.Stopwatch.Restart();
        // SCM-end
        var count = 0;

        while (search.Frontier.Count > 0 && count < NodeLimit && count < request.ExpansionLimit) // SCM
        {
            // Handle whether we need to pause if we've taken too long
            if (count % 20 == 0 && count > 0 && search.Stopwatch.Elapsed > PathTime) // SCM
            {
                // I had this happen once in testing but I don't think it should be possible?
                DebugTools.Assert(search.Frontier.Count > 0); // SCM
                return PathResult.Continuing;
            }

            count++;

            // Actual pathfinding here
            var currentNode = search.Frontier.Dequeue(); // SCM

            var currentCost = search.CostSoFar[currentNode]; // SCM
            foreach (var neighbor in currentNode.Neighbors)
            {
                var tileCost = GetTileCost(request, currentNode, neighbor);

                if (tileCost.Equals(0f))
                {
                    continue;
                }

                // f = g + h
                // gScore is distance to the start node
                // hScore is distance to the end node
                // SCM-start
                var gScore = currentCost + tileCost;
                if (search.CostSoFar.TryGetValue(neighbor, out var nextValue) && gScore >= nextValue)
                {
                    continue;
                }

                search.CameFrom[neighbor] = currentNode;
                search.CostSoFar[neighbor] = gScore;
                search.Frontier.Enqueue(neighbor, gScore);
                // SCM-end
            }
        }

        // SCM-start
        var (target, _) = random.Pick(search.CostSoFar);
        return ReconstructPath(request, search, target);
        // SCM-end
    }
}
