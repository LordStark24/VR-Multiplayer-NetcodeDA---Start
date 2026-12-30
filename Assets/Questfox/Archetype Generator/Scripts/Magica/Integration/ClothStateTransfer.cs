using MagicaCloth2;
using Unity.Mathematics;

namespace QFS
{
    internal static class ClothStateTransfer
    {
        internal static bool HasSettled(MagicaCloth cloth)
        {
            if (cloth == null || !cloth.IsValid()) return false;
            int team = cloth.Process.TeamId;
            if (!MagicaManager.Team.ContainsTeamData(team)) return false;
            ref var data = ref MagicaManager.Team.GetTeamDataRef(team);
            return data.IsValid && data.IsEnable && !data.IsReset && data.particleChunk.dataLength > 0;
        }

        internal static void Copy(MagicaCloth from, MagicaCloth to)
        {
            var source = MagicaManager.Team.GetTeamDataRef(from.Process.TeamId).particleChunk;
            var target = MagicaManager.Team.GetTeamDataRef(to.Process.TeamId).particleChunk;
            var simulation = MagicaManager.Simulation;
            var basePositions = simulation.basePosArray.GetNativeArray();
            var nextPositions = simulation.nextPosArray.GetNativeArray();
            var oldPositions = simulation.oldPosArray.GetNativeArray();
            var oldOrigins = simulation.oldPositionArray.GetNativeArray();
            var velocityPositions = simulation.velocityPosArray.GetNativeArray();
            var displayPositions = simulation.dispPosArray.GetNativeArray();
            var velocities = simulation.velocityArray.GetNativeArray();
            var realVelocities = simulation.realVelocityArray.GetNativeArray();
            var frictions = simulation.frictionArray.GetNativeArray();
            var staticFrictions = simulation.staticFrictionArray.GetNativeArray();
            var collisionNormals = simulation.collisionNormalArray.GetNativeArray();
            var nearest = new ParticleGrid(basePositions, source.startIndex, source.dataLength);
            for (int particle = target.startIndex; particle < target.startIndex + target.dataLength; particle++)
            {
                int match = nearest.Closest(basePositions[particle]);
                float3 shift = basePositions[particle] - basePositions[match];
                nextPositions[particle] = nextPositions[match] + shift;
                oldPositions[particle] = oldPositions[match] + shift;
                oldOrigins[particle] = oldOrigins[match] + shift;
                velocityPositions[particle] = velocityPositions[match] + shift;
                displayPositions[particle] = displayPositions[match] + shift;
                velocities[particle] = velocities[match];
                realVelocities[particle] = realVelocities[match];
                frictions[particle] = frictions[match];
                staticFrictions[particle] = staticFrictions[match];
                collisionNormals[particle] = collisionNormals[match];
            }
        }
    }
}
