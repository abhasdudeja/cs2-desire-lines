# The game clock: the frame is not the time of day

Found 2026-11-28 in the research repository this mod was extracted from. Labelling the hour of day as `(frame % 262144) / 262144 * 24` (the "naive hour") is WRONG: the game's real
clock (`TimeSystem.normalizedTime`, what the in-game UI shows) runs a constant offset behind it:

    real hour = (naive hour - clock_offset_h) mod 24        clock_offset_h = 8.23 h on the test save the finding was made on

Measured over several frames in one session (naive -> real): 17.74 -> 9.51, 18.01 -> 9.78, 18.31 -> 10.08; constant within a session. In a census taken on that save the quietest slice
labelled 12 h was really about 04:00 and the busiest one labelled 16.6 h about 08:20, the morning peak. **The offset is per save: never hard-code 8.23 in code.**

## What this mod does

* The recorder takes the hour of day from `TimeSystem.normalizedTime * 24` and the day from `TimeSystem.GetDay(frame, TimeData)`; it never derives either from the frame number. The
  12 two-hour slices of the store (`slice 0` = 00-02 ... `slice 11` = 22-24) are therefore real clock slices, and the day files are named by the game's own day number.
* Durations and "game minutes between cycles" are frame differences (`OdConst.FramesPerDay = 262144`, `FramesPerGameMinute = 262144 / 1440`), which are correct: only absolute hour labels
  suffer from the offset, not differences.
* Anything that labels an hour from a frame (a future export, a screenshot caption, a test) must read the game's clock, not the frame.

## What was fixed in the research repository (history, not part of this mod)

Its Python tools and C# reads were relabelled to the real clock, and old datasets were stamped with a recorded offset. None of that code is here. The affected conclusions were absolute hour
labels only ("evening", "peak", "14-16 h"); shares, totals and before / after deltas at matched buckets were unchanged. Old census slices `slice_NN` were naive hours [2NN, 2NN+2), i.e. real
hours [2NN - 8.23, 2NN - 6.23) on that save.

## Still to verify in the game

* The recorder's `hour` equals the in-game clock across a tick and the day increments at the in-game midnight (verified once on the lab save; repeat on a second save, which has its own offset).
* A new-game save has its own offset and has not been measured.
