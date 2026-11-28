namespace CS2Od.Flow
{
    /// <summary>
    /// The 64-bit key of one tracked road piece, packed so the game-free tracker needs no Entity type and the renderer can rebuild the entity:
    ///   bits 0-1   lane kind   1 car lane, 2 pedestrian lane, 3 track lane (a road edge carries one flow per kind: a sidewalk is not the carriageway)
    ///   bit  2     direction   0 = along the edge (start node to end node), 1 = against it (ignored for a lane key)
    ///   bit  3     what the entity is   0 = a road EDGE (drawn on the edge's centre line, shifted sideways by the mean lateral offset of the lanes used),
    ///                                   1 = a single LANE of a junction (an intersection's own lanes, drawn on the lane's curve)
    ///   bits 4-35  entity Index (32 bits)
    ///   bits 36-63 entity Version (28 bits)
    /// </summary>
    public static class OdFlowKey
    {
        public const int KindCar = 1, KindPed = 2, KindTrack = 3;
        private const long VersionMask = 0x0FFFFFFFL;

        public static long Pack(int index, int version, int kind, bool against, bool lane)
        {
            return (long)kind & 3L | (against ? 4L : 0L) | (lane ? 8L : 0L) | ((long)(uint)index << 4) | (((long)version & VersionMask) << 36);
        }

        public static void Unpack(long key, out int index, out int version, out int kind, out bool against, out bool lane)
        {
            kind = (int)(key & 3L);
            against = (key & 4L) != 0;
            lane = (key & 8L) != 0;
            index = (int)(uint)((key >> 4) & 0xFFFFFFFFL);
            version = (int)((key >> 36) & VersionMask);
        }

        /// <summary>The key of the same road piece in the other direction (an edge) or the key itself (a lane).</summary>
        public static long Opposite(long key) => (key & 8L) != 0 ? key : key ^ 4L;
    }
}
