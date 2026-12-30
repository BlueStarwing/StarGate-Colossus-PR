using Robust.Shared.Utility;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    private PathResult UpdateAStarPath(AStarPathRequest request)
    {
        if (request.Start.Equals(request.End))
        {
            return PathResult.Path;
        }

        if (request.Task.IsCanceled)
        {
            return PathResult.NoPath;
        }

        // SCM-start
        DebugTools.Assert(!request.Task.IsCompleted);
        var startNode = GetPoly(request.Start);
        var endNode = GetPoly(request.End);
        if (startNode == null || endNode == null)
            return PathResult.NoPath;

        var search = BeginSearch(request, startNode);
        if (search == null)
            return PathResult.NoPath;

        search.Stopwatch.Restart();
        var currentNode = startNode;
        // SCM-end
        var count = 0;
        var arrived = false;

        while (search.Frontier.Count > 0 && count < NodeLimit) // SCM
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
            currentNode = search.Frontier.Dequeue(); // SCM

            // If we're inside the required distance OR we're at the end node.
            if ((request.Distance > 0f &&
                currentNode.Coordinates.TryDistance(EntityManager, request.End, out var distance) &&
                distance <= request.Distance) ||
                currentNode.Equals(endNode))
            {
                arrived = true;
                break;
            }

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
                // pFactor is tie-breaker where the fscore is otherwise equal.
                // See http://theory.stanford.edu/~amitp/GameProgramming/Heuristics.html#breaking-ties
                // There's other ways to do it but future consideration
                // The closer the fScore is to the actual distance then the better the pathfinder will be
                // (i.e. somewhere between 1 and infinite)
                // Can use hierarchical pathfinder or whatever to improve the heuristic but this is fine for now.
                var hScore = OctileDistance(endNode, neighbor) * (1.0f + 1.0f / 1000.0f);
                var fScore = gScore + hScore;
                search.Frontier.Enqueue(neighbor, fScore);
                // SCM-end
            }
        }

        if (!arrived)
        {
            return PathResult.NoPath;
        }

        return ReconstructPath(request, search, currentNode); // SCM
    }
}
