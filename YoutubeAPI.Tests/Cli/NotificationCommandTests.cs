using System.Text.Json;
using Xunit;
using YoutubeAPI.Cli;
using YoutubeAPI.Cli.Formatting;
using YoutubeAPI.Cli.Models;
using YoutubeAPI.Cli.Serialization;
using YoutubeAPI.Models.Account;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests.Cli;

public sealed class NotificationCommandTests
{
    private const string SampleVideoId = "dQw4w9WgXcQ";
    private const string SampleCommentId = "UgxKRE2N6abc1234567890";

    [Fact]
    public void CliJsonContextSerializesNotificationsAndCountResults()
    {
        var notification = new Notification(
            new NotificationId("notif-123"),
            "Creator uploaded: New Video",
            "1 hour ago",
            null,
            false,
            null,
            [],
            new VideoNotificationTarget(new VideoId(SampleVideoId), LinkedCommentId: new CommentId(SampleCommentId))
            {
                Url = new Uri($"https://www.youtube.com/watch?v={SampleVideoId}&lc={SampleCommentId}")
            },
            "Important",
            CanMarkAsRead: true,
            CanHide: true,
            CanMuteChannel: false);

        var json = JsonSerializer.Serialize(notification, CliJsonContext.Default.Notification);
        using (var doc = JsonDocument.Parse(json))
        {
            Assert.Equal("notif-123", doc.RootElement.GetProperty("id").GetString());
            Assert.False(doc.RootElement.GetProperty("isRead").GetBoolean());
            Assert.Equal("video", doc.RootElement.GetProperty("target").GetProperty("kind").GetString());
            Assert.Equal(SampleVideoId, doc.RootElement.GetProperty("target").GetProperty("videoId").GetString());
            Assert.Equal(SampleCommentId, doc.RootElement.GetProperty("target").GetProperty("linkedCommentId").GetString());
        }

        var countJson = JsonSerializer.Serialize(new NotificationCountResult(5), CliJsonContext.Default.NotificationCountResult);
        using (var doc = JsonDocument.Parse(countJson))
        {
            Assert.Equal(5, doc.RootElement.GetProperty("unreadCount").GetInt32());
        }

        var actionJson = JsonSerializer.Serialize(
            new NotificationActionResult(true, "hide", new NotificationId("notif-123")),
            CliJsonContext.Default.NotificationActionResult);
        using (var doc = JsonDocument.Parse(actionJson))
        {
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("hide", doc.RootElement.GetProperty("action").GetString());
            Assert.Equal("notif-123", doc.RootElement.GetProperty("notificationId").GetString());
        }
    }

    [Fact]
    public void TableFormatterRendersNotificationsAndCount()
    {
        var notification = new Notification(
            new NotificationId("notif-1"),
            "Creator uploaded: Hello World",
            "10 minutes ago",
            null,
            false,
            null,
            [],
            new VideoNotificationTarget(new VideoId(SampleVideoId)));

        using var writer = new StringWriter();
        TableFormatter.RenderNotifications([notification], null, writer);
        var output = writer.ToString();

        Assert.Contains("unread", output, StringComparison.Ordinal);
        Assert.Contains("notif-1", output, StringComparison.Ordinal);
        Assert.Contains("Creator uploaded: Hello World", output, StringComparison.Ordinal);
        Assert.Contains($"video:{SampleVideoId}", output, StringComparison.Ordinal);

        using var countWriter = new StringWriter();
        TableFormatter.RenderNotificationCount(new NotificationCountResult(4), countWriter);
        Assert.Contains("Unread notifications: 4", countWriter.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AccountNotificationsHelpExitsZero()
    {
        var code = await Program.Main(["account", "notifications", "--help"]);
        Assert.Equal(0, code);
    }
}
