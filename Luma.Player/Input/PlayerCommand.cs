namespace Luma;

public enum PlayerCommand
{
    Open, PlayPause, Next, Previous, SeekForward, SeekBack, SeekForwardSmall, SeekBackSmall, SeekForwardLarge, SeekBackLarge, JumpToTime,
    SeekPercent0, SeekPercent1, SeekPercent2, SeekPercent3, SeekPercent4, SeekPercent5, SeekPercent6, SeekPercent7, SeekPercent8, SeekPercent9,
    FrameForward, VolumeUp, VolumeDown, Mute, Fullscreen, ExitFullscreen, SpeedUp, SpeedDown, SpeedReset,
    CycleAudioTrack, CycleSubtitle, SubtitleDelayUp, SubtitleDelayDown, AudioDelayUp, AudioDelayDown, NextChapter, PreviousChapter, LoopAB, Snapshot,
    CycleAspectRatio, CycleCrop, CycleRepeat, ToggleSidebar, MiniPlayer, AlwaysOnTop, MediaInfo, ShowShortcuts, Stop,
    AddToPlaylist, SwitchList, SavePlaylist, UndoPlaylist
}
