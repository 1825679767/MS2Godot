/*
Copyright (c) 2009-2010 Mikko Mononen memon@inside.org
recast4j copyright (c) 2015-2019 Piotr Piastucki piotr@jtilia.org
DotRecast Copyright (c) 2023-2024 Choi Ikpil ikpil@naver.com

This software is provided 'as-is', without any express or implied
warranty.  In no event will the authors be held liable for any damages
arising from the use of this software.
Permission is granted to anyone to use this software for any purpose,
including commercial applications, and to alter it and redistribute it
freely, subject to the following restrictions:
1. The origin of this software must not be misrepresented; you must not
 claim that you wrote the original software. If you use this software
 in a product, an acknowledgment in the product documentation would be
 appreciated but is not required.
2. Altered source versions must be plainly marked as such, and must not be
 misrepresented as being the original software.
3. This notice may not be removed or altered from any source distribution.
*/

using DotRecast.Core.Numerics;

namespace DotRecast.Recast
{
    /// A dynamic heightfield representing obstructed space.
    /// @ingroup recast
    public class RcHeightfield
    {
        public readonly int width; //< The width of the heightfield. (Along the x-axis in cell units.)
        public readonly int height; //< The height of the heightfield. (Along the z-axis in cell units.)
        public readonly RcVec3f bmin; //< The minimum bounds in world space. [(x, y, z)]
        public RcVec3f bmax; //< The maximum bounds in world space. [(x, y, z)]
        public readonly float cs; //< The size of each cell. (On the xz-plane.)
        public readonly float ch; //< The height of each cell. (The minimum increment along the y-axis.)
        // Altered from the release: spans are structs in chunks with a free list (Span, AllocSpan, FreeSpan), linked by index.
        public readonly int[] spans; //< Heightfield of spans (width*height): each column's lowest span (an index for Span), 0 when empty.

        // Added (not in the release): per column, the span RcRasterizations.AddSpan added last (it merged away any span
        // it replaced), 0 before the first; AddSpan starts its walk there when the new span lies above it.
        internal readonly int[] lastAdded;
        internal readonly int[] belowLastAdded;   // the span under it in its column, 0 when it is the lowest

        // The spans, by index, in chunks of ChunkSize (altered from the release, which had one object per span and a
        // pool of objects): index 0 is never used, so a 0 link ends a column. Freed spans go on a free list linked
        // through RcSpan.next.
        private const int ChunkBits = 16;
        private const int ChunkSize = 1 << ChunkBits;
        private RcSpan[][] chunks = new RcSpan[16][];
        private int chunkCount;
        private int used = 1;
        private int freelist;

        /** Border size in cell units */
        public readonly int borderSize;

        public RcHeightfield(int width, int height, RcVec3f bmin, RcVec3f bmax, float cs, float ch, int borderSize)
        {
            this.width = width;
            this.height = height;
            this.bmin = bmin;
            this.bmax = bmax;
            this.cs = cs;
            this.ch = ch;
            this.borderSize = borderSize;
            spans = new int[width * height];
            lastAdded = new int[width * height];
            belowLastAdded = new int[width * height];
        }

        /// The span at index (from spans or RcSpan.next).
        public ref RcSpan Span(int index) => ref chunks[index >> ChunkBits][index & (ChunkSize - 1)];

        /// A new span's index, from the free list or the next unused one.
        public int AllocSpan()
        {
            if (freelist != 0)
            {
                int index = freelist;
                freelist = Span(index).next;
                return index;
            }

            if (used >> ChunkBits == chunkCount)
            {
                if (chunkCount == chunks.Length)
                {
                    System.Array.Resize(ref chunks, chunks.Length * 2);
                }

                chunks[chunkCount++] = new RcSpan[ChunkSize];
            }

            return used++;
        }

        /// Puts the span back for AllocSpan to use again.
        public void FreeSpan(int index)
        {
            Span(index).next = freelist;
            freelist = index;
        }
    }
}