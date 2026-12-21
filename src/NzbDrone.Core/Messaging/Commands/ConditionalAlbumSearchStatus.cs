namespace NzbDrone.Core.Messaging.Commands
{
    public enum ConditionalAlbumSearchStatus
    {
        Invalid,
        Accepted,
        Existing,
        Conflict
    }
}
