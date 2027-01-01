// Jellyfin 10.11 moved the media-segment API: IMediaSegmentProvider and IMediaSegmentManager to
// MediaBrowser.Controller.MediaSegments, MediaSegmentType to Jellyfin.Database.Implementations.Enums.
// The types are otherwise the same, so the code below them is shared by every build (see
// ../JellyfinTarget.props).
#if JELLYFIN_10_11_OR_NEWER
global using MediaBrowser.Controller.MediaSegments;
global using Jellyfin.Database.Implementations.Enums;
#endif
