using VideoService.Api.Mapping;
using VideoService.Application.Videos;
using VideoService.Core;
using Xunit;

namespace VideoService.IntegrationTests;

public sealed class FailureContractTests
{
    [Theory]
    [InlineData("duration_too_long", "three-hour", false)]
    [InlineData("non_square_pixels", "square pixels", false)]
    [InlineData("hdr_unsupported", "HDR", false)]
    [InlineData("processing_timeout", "too long", true)]
    [InlineData("output_validation_failed", "playback validation", false)]
    public void TerminalFailureHasSpecificSafeMessage(string code, string explanation, bool retryable)
    {
        var status = new VideoStatus(Guid.NewGuid(), "Video", VideoState.Failed, null, 1, null, [], code,
            DateTime.UtcNow, DateTime.UtcNow);

        var error = VideoStatusResponseMapper.Map(status).Error;

        Assert.NotNull(error);
        Assert.Equal(code, error.Code);
        Assert.Contains(explanation, error.Message);
        Assert.Equal(retryable, error.Retryable);
    }

    [Fact]
    public void AutomaticRetryDoesNotDisplayTerminalFailure()
    {
        var status = new VideoStatus(Guid.NewGuid(), "Video", VideoState.Queued, null, 1, null, [],
            "processing_timeout", DateTime.UtcNow, DateTime.UtcNow);

        Assert.Null(VideoStatusResponseMapper.Map(status).Error);
    }
}
