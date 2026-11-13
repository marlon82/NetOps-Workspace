using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace ACLISessionManager.Wpf.Services
{
    internal static class TopologyPortLabelLayout
    {
        public static Rect Place(Point anchor, Vector direction, Size size, Rect ownNode, double linkLength, IReadOnlyList<Rect> nodes, IReadOnlyList<Rect> labels)
        {
            if (direction.Length < .0001) direction = new Vector(1, 0);
            direction.Normalize();
            var distance = Math.Abs(direction.X) * size.Width / 2 + Math.Abs(direction.Y) * size.Height / 2 + 8;
            // Faceplates connect inside the full node bounds (including the title).
            // First leave this node; then keep collision avoidance local to its end.
            var clearance = ownNode;
            clearance.Inflate(size.Width / 2 + 6, size.Height / 2 + 6);
            if (clearance.Contains(anchor))
            {
                var tx = direction.X > .0001 ? (clearance.Right - anchor.X) / direction.X : direction.X < -.0001 ? (clearance.Left - anchor.X) / direction.X : double.PositiveInfinity;
                var ty = direction.Y > .0001 ? (clearance.Bottom - anchor.Y) / direction.Y : direction.Y < -.0001 ? (clearance.Top - anchor.Y) / direction.Y : double.PositiveInfinity;
                distance = Math.Max(distance, Math.Min(tx, ty) + 1);
            }
            var normal = new Vector(-direction.Y, direction.X);
            var forwardRoom = Math.Min(32, Math.Max(0, linkLength / 2 - distance));
            var offsets = (from forward in new[] { 0d, 8, 16, 24, 32 }
                           from side in new[] { 0d, 12, -12, 24, -24, 36, -36 }
                           where forward <= forwardRoom
                           orderby forward * forward + side * side
                           select (forward, side)).ToList();
            Rect? firstSafe = null;
            var fallback = new Rect(anchor.X + direction.X * distance - size.Width / 2, anchor.Y + direction.Y * distance - size.Height / 2, size.Width, size.Height);
            foreach (var (forward, side) in offsets)
            {
                var center = anchor + direction * (distance + forward) + normal * side;
                var candidate = new Rect(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height);
                if (nodes.Any(node => node.IntersectsWith(candidate))) continue;
                firstSafe ??= candidate;
                var occupied = candidate; occupied.Inflate(3, 2);
                if (!labels.Any(label => label.IntersectsWith(occupied))) return candidate;
            }
            // Prefer a nearby overlap over moving this endpoint's label towards
            // the other device or hundreds of pixels away during dragging.
            return firstSafe ?? fallback;
        }
    }
}
