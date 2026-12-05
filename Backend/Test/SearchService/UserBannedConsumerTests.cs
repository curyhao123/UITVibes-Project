using RabbitMQ.Client;
using SearchService.Messaging;

namespace Test.SearchService;

public class UserBannedConsumerTests
{
    [Fact]
    public void QueueName_IsDedicatedToSearchService()
    {
        // Queue riêng: nếu dùng chung "user.banned" với UserService,
        // RabbitMQ sẽ chia message ngẫu nhiên và SearchService có thể không nhận được event.
        Assert.Equal("user.banned.search", UserBannedConsumer.QueueName);
        Assert.NotEqual("user.banned", UserBannedConsumer.QueueName);
    }

    [Fact]
    public void Event_DeserializesUserIdAndBanState()
    {
        var json = "{\"UserId\":\"11111111-1111-1111-1111-111111111111\",\"IsBanned\":true,\"UpdatedAt\":\"2026-12-01T00:00:00Z\"}";
        var evt = System.Text.Json.JsonSerializer.Deserialize<UserBannedSearchEvent>(json);

        Assert.NotNull(evt);
        Assert.Equal(Guid.Parse("11111111-1111-1111-1111-111111111111"), evt!.UserId);
        Assert.True(evt.IsBanned);
    }
}
