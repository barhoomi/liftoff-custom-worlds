using UnityEngine;

namespace CustomWorlds
{
    /// <summary>
    /// How much a map shows, in three steps. High is the full look. The others save on what costs the graphics card the most: the mirror in glossy
    /// floors and the blur of frosted glass (docs/how-it-works.md, "Frame time"). Everything in the map stays, so that a race is the same on every
    /// computer. Takes effect at once.
    /// </summary>
    public static class MapDetail
    {
        /// <summary>0 low, 1 medium, 2 high.</summary>
        public static int Level { get; private set; } = 2;

        /// <summary>Size of the mirror picture. A smaller one saves nothing, so it is there or not.</summary>
        private static readonly float[] Mirror = { 0, 0.5f, 0.5f };
        /// <summary>How often each point of a glossy floor or a frosted pane looks at the picture it blurs.</summary>
        private static readonly float[] Points = { 8, 16, 32 };

        /// <param name="mirrors">Whether the player wants floors to reflect the room at all.</param>
        public static void Use(int level, bool mirrors)
        {
            Level = Mathf.Clamp(level, 0, 2);
            FloorMirror.Detail = mirrors ? Mirror[Level] : 0;
            Shader.SetGlobalFloat("_MirrorRays", Points[Level]);
            Shader.SetGlobalFloat("_FrostedPoints", Points[Level]);
        }
    }
}
