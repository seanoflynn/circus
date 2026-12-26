namespace Circus.Api.Streaming;

public sealed class StreamOptions
{
    // Messages waiting for one client before it is dropped.
    public int QueueCapacity { get; set; } = 1024;
}
