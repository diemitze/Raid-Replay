namespace RaidReplay
{
    // LateUpdate and OnGUI can both see the same key press.
    internal struct ArchiveEscape
    {
        bool held;

        internal void Reset(bool down) => held = down;

        internal bool Poll(bool down, bool resumed)
        {
            bool pressed = down && !held && !resumed;
            held = down;
            return pressed;
        }

        internal bool KeyDown(bool archiveUpdated)
        {
            bool pressed = archiveUpdated && !held;
            held = true;
            return pressed;
        }
    }
}
