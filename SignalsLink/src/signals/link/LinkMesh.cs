using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace SignalsLink.src.signals.link
{
    /// <summary>
    /// Builds the sagging catenary mesh of a link between two anchor points. Mirror of the
    /// Signals <c>WireMesh</c>, but thicker and with a deeper sag. Thickness, sag and texture come
    /// from the <see cref="LinkProfile"/> of the line's kind, so a hose and a sleeve share the
    /// geometry code but not their look.
    /// </summary>
    static class LinkMesh
    {
        /// <summary>Span, in blocks, from which a link hangs with its full sag.</summary>
        const float FullSagSpan = 2f;

        // https://en.wikipedia.org/wiki/Catenary
        static float Catenary(float x, float d, float a)
        {
            return a * ((float)Math.Cosh((x - (d / 2)) / a) - (float)Math.Cosh((d / 2) / a));
        }

        static Vec3f CrossProduct(Vec3f v1, Vec3f v2)
        {
            float x = v1.Y * v2.Z - v2.Y * v1.Z;
            float y = (v1.X * v2.Z - v2.X * v1.Z) * -1;
            float z = v1.X * v2.Y - v2.X * v1.Y;
            var rtn = new Vec3f(x, y, z);
            rtn.Normalize();
            return rtn;
        }

        static public MeshData MakeLinkMesh(Vec3f pos1, Vec3f pos2, LinkProfile profile)
            => MakeLinkMesh(pos1, pos2, null, null, null, 0f, profile);

        static public MeshData MakeLinkMesh(Vec3f pos1, Vec3f pos2, Vec3f p1ExitDir, Vec3f p2ExitDir, LinkProfile profile)
            => MakeLinkMesh(pos1, pos2, p1ExitDir, p2ExitDir, null, 0f, profile);

        /// <summary>
        /// Builds the hose mesh, optionally swaying the hanging part horizontally along
        /// <paramref name="swayDir"/> by <paramref name="swayAmount"/> (signed). The offset is
        /// weighted by each sample's sag depth, so the anchored ends stay put and the lowest point
        /// swings the most — the "water pulsing through a garden hose" wobble.
        /// </summary>
        static public MeshData MakeLinkMesh(Vec3f pos1, Vec3f pos2, Vec3f swayDir, float swayAmount, LinkProfile profile)
            => MakeLinkMesh(pos1, pos2, null, null, swayDir, swayAmount, profile);

        /// <summary>
        /// Builds a hanging hose with optional valve lead-ins. A lead-in leaves a valve along its
        /// mounting axis, then turns diagonally toward the hanging middle. Texture coordinates are
        /// based on distance travelled along the resulting path, rather than its end-to-end chord.
        /// </summary>
        static public MeshData MakeLinkMesh(Vec3f pos1, Vec3f pos2, Vec3f p1ExitDir, Vec3f p2ExitDir, Vec3f swayDir, float swayAmount, LinkProfile profile, List<float> weights = null)
        {
            float t = profile.Thickness;
            float catenaryA = profile.CatenaryA;
            float dist = pos2.DistanceTo(pos1);
            Vec3f chord = dist > 1e-6f ? (pos2 - pos1) * (1f / dist) : new Vec3f(0, 0, 1);

            // Lead-in segments are short enough to read as the hose leaving the valve, not as a
            // rigid pipe. Their count grows with the turn needed to meet the hanging middle. On a
            // short span - two junctions side by side - the leads shrink so that both together
            // take at most half of it; without them the hose left the socket along the chord,
            // i.e. out of its side wall.
            const float LeadSegmentLength = 0.06f;
            const float MinLeadSpan = 0.2f;
            float maxLeadLength = dist * 0.25f;
            bool useP1Lead = p1ExitDir != null && dist > MinLeadSpan;
            bool useP2Lead = p2ExitDir != null && dist > MinLeadSpan;

            List<Vec3f> p1Lead = useP1Lead ? BuildValveLead(pos1, p1ExitDir, chord, LeadSegmentLength, maxLeadLength) : null;
            List<Vec3f> p2Lead = useP2Lead ? BuildValveLead(pos2, p2ExitDir, chord * -1f, LeadSegmentLength, maxLeadLength) : null;
            Vec3f middleStart = p1Lead != null ? p1Lead[p1Lead.Count - 1] : pos1;
            Vec3f middleEnd = p2Lead != null ? p2Lead[p2Lead.Count - 1] : pos2;

            float middleDist = middleEnd.DistanceTo(middleStart);
            int nSec = (int)Math.Floor(middleDist * 2);
            nSec = nSec > 5 ? nSec : 5;

            // The catenary below is sampled in normalized length, so on its own it sags the same
            // number of blocks whatever the span - a one-block hose between two junctions drooped
            // as deep as a ten-block one. Scale the sag down on spans shorter than FullSagSpan;
            // everything from that span up looks as it always did.
            float sagScale = Math.Min(1f, middleDist / FullSagSpan);

            // Preferred seam axis. It is projected onto the plane perpendicular to each local
            // segment below: at a sharp valve bend it can otherwise become parallel to the first
            // segment and collapse the hose's square cross-section into a flat line.
            Vec3f preferredB = new Vec3f(-chord.Z, 0, chord.X).Normalize();
            if (chord.Z == 0 && chord.X == 0)
            {
                preferredB = new Vec3f(1, 0, 0);
            }

            List<Vec3f> positions = new List<Vec3f>();
            List<float> dyArr = new List<float>();
            if (p1Lead != null)
            {
                // The final lead point is also the first catenary sample below.
                for (int j = 0; j < p1Lead.Count - 1; j++) AddFixedPoint(positions, dyArr, p1Lead[j]);
            }

            float minDy = 0f; // deepest (most negative) sag, for weighting the sway
            for (int j = 0; j <= nSec; j++)
            {
                Vec3f dPos = middleEnd - middleStart;
                float x = dPos.X / nSec * j;
                float y = dPos.Y / nSec * j;
                float z = dPos.Z / nSec * j;
                float l = (float)Math.Sqrt(x * x + y * y + z * z);
                float dy = middleDist > 1e-6f ? sagScale * Catenary(l / middleDist, 1, catenaryA) : 0f;
                dyArr.Add(dy);
                if (dy < minDy) minDy = dy;
                positions.Add(middleStart + new Vec3f(x, y + dy, z));
            }

            if (p2Lead != null)
            {
                // The last catenary sample is the outermost point of this lead. Walk its remaining
                // points back toward the valve so the whole trajectory stays continuous.
                for (int j = p2Lead.Count - 2; j >= 0; j--) AddFixedPoint(positions, dyArr, p2Lead[j]);
            }

            int pointCount = positions.Count;
            int faceVertices=pointCount*2, faceIndices=(pointCount-1)*6;
            MeshData mesh=new MeshData(faceVertices*4,faceIndices*4);
            MeshData mesh_top=new MeshData(faceVertices,faceIndices);
            MeshData mesh_bot=new MeshData(faceVertices,faceIndices);
            MeshData mesh_side=new MeshData(faceVertices,faceIndices);
            MeshData mesh_side2=new MeshData(faceVertices,faceIndices);
            if(weights!=null)
                for(int face=0;face<4;face++)
                    for(int j=0;j<pointCount;j++)
                    { float w=minDy<0 ? dyArr[j]/minDy : 0; weights.Add(w); weights.Add(w); }

            // Let the hose enter its attachment holes by half its thickness. This matters most
            // for very short valve-to-valve connections, where an exactly flush endpoint reads
            // as a flattened cap instead of a hose disappearing into the anchor.
            if (pointCount > 1)
            {
                Vec3f firstDirection = (positions[1] - positions[0]).Normalize();
                Vec3f lastDirection = (positions[pointCount - 1] - positions[pointCount - 2]).Normalize();
                positions[0] -= firstDirection * (t * 0.5f);
                positions[pointCount - 1] += lastDirection * (t * 0.5f);
            }

            float[] pathLength = new float[pointCount];
            for (int j = 1; j < pointCount; j++) pathLength[j] = pathLength[j - 1] + positions[j].DistanceTo(positions[j - 1]);

            // Sway the hanging part horizontally, weighted by sag depth (ends fixed, middle most).
            if (swayDir != null && swayAmount != 0f && minDy < 0f)
            {
                for (int j = 0; j < pointCount; j++)
                {
                    float w = dyArr[j] / minDy; // 0 at the anchors, 1 at the deepest point
                    positions[j].X += swayDir.X * swayAmount * w;
                    positions[j].Z += swayDir.Z * swayAmount * w;
                }
            }

            Vec3f pos, pos_next, pos_before, direction, a, b;

            for (int j = 0; j < pointCount; j++)
            {
                pos = positions[j];
                pos_next = j < pointCount - 1 ? positions[j + 1] : positions[j];
                pos_before = j > 0 ? positions[j - 1] : positions[j];
                direction = (pos_next - pos_before).Normalize();

                b = GetCrossSectionAxis(direction, preferredB);
                a = CrossProduct(direction, b * -1);

                // Repeats per block comes from the profile: the across-the-line density is fixed
                // by the thickness (a face is 2t wide and spans uv_v of the texture), so tying the
                // lengthwise density to the thickness as well is what keeps the weave square.
                float u = pathLength[j] * profile.TextureRepeatsPerBlock;
                int color = 1;
                float uv_v = profile.TextureVSpan;

                // The leather texture has a horizontal seam across its middle. ONE side face
                // (mesh_side) straddles that middle, so the seam runs lengthwise along the hose.
                // Every other face samples the seam-free top band (0..uv_v) — plain brown.
                const float SeamCenter = 0.5f; // seam is in the middle of the texture
                float seamLo = SeamCenter - uv_v * 0.5f;
                float seamHi = SeamCenter + uv_v * 0.5f;

                var topLeft=pos-b*t+a*t;
                var topRight=pos+b*t+a*t;
                var bottomLeft=pos-b*t-a*t;
                var bottomRight=pos+b*t-a*t;
                mesh_top.AddVertex(topLeft.X,topLeft.Y,topLeft.Z,u,0,color);
                mesh_top.AddVertex(topRight.X,topRight.Y,topRight.Z,u,uv_v,color);
                mesh_bot.AddVertex(bottomLeft.X,bottomLeft.Y,bottomLeft.Z,u,0,color);
                mesh_bot.AddVertex(bottomRight.X,bottomRight.Y,bottomRight.Z,u,uv_v,color);
                mesh_side.AddVertex(topLeft.X,topLeft.Y,topLeft.Z,u,seamHi,color);
                mesh_side.AddVertex(bottomLeft.X,bottomLeft.Y,bottomLeft.Z,u,seamLo,color);
                mesh_side2.AddVertex(topRight.X,topRight.Y,topRight.Z,u,uv_v,color);
                mesh_side2.AddVertex(bottomRight.X,bottomRight.Y,bottomRight.Z,u,0,color);

                mesh_top.Flags[2 * j] = VertexFlags.PackNormal(new Vec3f(0, 1, 0));
                mesh_top.Flags[2 * j + 1] = VertexFlags.PackNormal(new Vec3f(0, 1, 0));
                mesh_bot.Flags[2 * j] = VertexFlags.PackNormal(new Vec3f(0, -1, 0));
                mesh_bot.Flags[2 * j + 1] = VertexFlags.PackNormal(new Vec3f(0, -1, 0));
                mesh_side.Flags[2 * j] = VertexFlags.PackNormal(-b.X, -b.Y, -b.Z);
                mesh_side.Flags[2 * j + 1] = VertexFlags.PackNormal(-b.X, -b.Y, -b.Z);
                mesh_side2.Flags[2 * j] = VertexFlags.PackNormal(b);
                mesh_side2.Flags[2 * j + 1] = VertexFlags.PackNormal(b);
            }

            for (int j = 0; j < pointCount - 1; j++)
            {
                int offset = 2 * j;

                mesh_top.AddIndex(offset); mesh_top.AddIndex(offset + 3); mesh_top.AddIndex(offset + 2);
                mesh_top.AddIndex(offset); mesh_top.AddIndex(offset + 1); mesh_top.AddIndex(offset + 3);

                mesh_bot.AddIndex(offset); mesh_bot.AddIndex(offset + 3); mesh_bot.AddIndex(offset + 1);
                mesh_bot.AddIndex(offset); mesh_bot.AddIndex(offset + 2); mesh_bot.AddIndex(offset + 3);

                mesh_side.AddIndex(offset); mesh_side.AddIndex(offset + 3); mesh_side.AddIndex(offset + 1);
                mesh_side.AddIndex(offset); mesh_side.AddIndex(offset + 2); mesh_side.AddIndex(offset + 3);

                mesh_side2.AddIndex(offset); mesh_side2.AddIndex(offset + 3); mesh_side2.AddIndex(offset + 2);
                mesh_side2.AddIndex(offset); mesh_side2.AddIndex(offset + 1); mesh_side2.AddIndex(offset + 3);
            }

            mesh.AddMeshData(mesh_top);
            mesh.AddMeshData(mesh_bot);
            mesh.AddMeshData(mesh_side);
            mesh.AddMeshData(mesh_side2);
            mesh.Rgba.Fill((byte)255);

            return mesh;
        }

        private static Vec3f GetCrossSectionAxis(Vec3f direction, Vec3f preferredAxis)
        {
            float projection = direction.X * preferredAxis.X + direction.Y * preferredAxis.Y + direction.Z * preferredAxis.Z;
            Vec3f perpendicular = preferredAxis - direction * projection;
            float lengthSquared = perpendicular.X * perpendicular.X + perpendicular.Y * perpendicular.Y + perpendicular.Z * perpendicular.Z;
            if (lengthSquared > 1e-6f) return perpendicular * (1f / (float)Math.Sqrt(lengthSquared));

            // The preferred seam axis is parallel to this segment. Pick a world axis that isn't.
            Vec3f fallback = Math.Abs(direction.Y) < 0.9f ? new Vec3f(0, 1, 0) : new Vec3f(1, 0, 0);
            return CrossProduct(direction, fallback);
        }

        private static List<Vec3f> BuildValveLead(Vec3f start, Vec3f exitDir, Vec3f targetDir, float segmentLength, float maxLength)
        {
            float dot = exitDir.X * targetDir.X + exitDir.Y * targetDir.Y + exitDir.Z * targetDir.Z;
            dot = Math.Max(-1f, Math.Min(1f, dot));
            float angle = (float)(Math.Acos(dot) * 180.0 / Math.PI);
            int segments = angle < 45f ? 1 : angle < 90f ? 2 : 3;
            segmentLength = Math.Min(segmentLength, maxLength / segments);

            List<Vec3f> points = new List<Vec3f> { start };
            Vec3f point = start;
            for (int segment = 0; segment < segments; segment++)
            {
                // The first segment leaves straight along the valve axis. Later segments turn an
                // equal portion toward the hose direction; the catenary completes the final turn.
                float turn = (float)segment / segments;
                Vec3f direction = (exitDir * (1f - turn) + targetDir * turn).Normalize();
                point += direction * segmentLength;
                points.Add(point);
            }

            return points;
        }

        private static void AddFixedPoint(List<Vec3f> positions, List<float> dyArr, Vec3f point)
        {
            positions.Add(point);
            dyArr.Add(0f);
        }
    }
}
