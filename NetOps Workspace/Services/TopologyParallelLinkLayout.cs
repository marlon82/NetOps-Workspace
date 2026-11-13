using System;
using System.Collections.Generic;
using System.Linq;

namespace ACLISessionManager.Wpf.Services
{
    internal static class TopologyParallelLinkLayout
    {
        /// <summary>
        /// Maps a logical parallel-link lane into the space available on both
        /// device faces. All lanes use one shared scale, so none of them collapse
        /// onto the same edge when the devices are arranged horizontally.
        /// </summary>
        internal static double EndpointOffset(
            double offset,
            IReadOnlyCollection<double> pairOffsets,
            double normalX,
            double normalY,
            double aHalfWidth,
            double aHalfHeight,
            double bHalfWidth,
            double bHalfHeight)
        {
            if (pairOffsets == null || pairOffsets.Count <= 1)
                return ClampSingle(offset, normalX, normalY, aHalfWidth, aHalfHeight, bHalfWidth, bHalfHeight);

            var minimum = pairOffsets.Min();
            var maximum = pairOffsets.Max();
            var center = (minimum + maximum) / 2d;
            var centeredOffset = offset - center;
            var largestCenteredOffset = Math.Max(Math.Abs(minimum - center), Math.Abs(maximum - center));
            if (largestCenteredOffset < .001) return 0;

            return centeredOffset * AvailableScale(
                largestCenteredOffset,
                normalX,
                normalY,
                aHalfWidth,
                aHalfHeight,
                bHalfWidth,
                bHalfHeight);
        }

        private static double ClampSingle(
            double offset,
            double normalX,
            double normalY,
            double aHalfWidth,
            double aHalfHeight,
            double bHalfWidth,
            double bHalfHeight) => offset * AvailableScale(
                Math.Abs(offset), normalX, normalY,
                aHalfWidth, aHalfHeight, bHalfWidth, bHalfHeight);

        private static double AvailableScale(
            double maximumOffset,
            double normalX,
            double normalY,
            double aHalfWidth,
            double aHalfHeight,
            double bHalfWidth,
            double bHalfHeight)
        {
            if (maximumOffset < .001) return 1;
            const double edgeInset = .82;
            var scale = 1d;
            var horizontal = Math.Abs(normalX) * maximumOffset;
            var vertical = Math.Abs(normalY) * maximumOffset;
            if (horizontal > .001)
                scale = Math.Min(scale, Math.Min(aHalfWidth, bHalfWidth) * edgeInset / horizontal);
            if (vertical > .001)
                scale = Math.Min(scale, Math.Min(aHalfHeight, bHalfHeight) * edgeInset / vertical);
            return Math.Max(0, Math.Min(1, scale));
        }
    }
}
