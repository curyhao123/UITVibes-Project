using System.Reflection;

namespace Test.SearchService;

/// <summary>
/// Đảm bảo event "user.banned" được publish tới TẤT CẢ queue mà các service đang
/// consume. Nếu thiếu một queue thì service đó không bao giờ nhận được event ban
/// (RabbitMQ chỉ đẩy message tới queue đã được publish routingKey).
/// </summary>
public class UserBannedQueueRoutingTests
{
    private const string SearchQueue = "user.banned.search";

    [Theory]
    [InlineData("AuthService.Messaging.RabbitMQPublisher")]
    [InlineData("PostService.Messaging.Implementation.UserBannedPublisher")]
    public void Publisher_PublishesToSearchQueue(string typeName)
    {
        var type = FindType(typeName);
        Assert.NotNull(type);

        var field = type!
            .GetFields(BindingFlags.NonPublic | BindingFlags.Static)
            .FirstOrDefault(f => f.FieldType == typeof(string[])
                             && f.Name.Contains("Queues", StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(field);
        var queues = (string[])field!.GetValue(null)!;
        Assert.Contains(SearchQueue, queues);
    }

    [Fact]
    public void Publisher_PublishesToExistingUserServiceAndAuthQueues()
    {
        foreach (var typeName in new[]
                 {
                     "AuthService.Messaging.RabbitMQPublisher",
                     "PostService.Messaging.Implementation.UserBannedPublisher"
                 })
        {
            var type = FindType(typeName)!;
            var field = type
                .GetFields(BindingFlags.NonPublic | BindingFlags.Static)
                .First(f => f.FieldType == typeof(string[])
                           && f.Name.Contains("Queues", StringComparison.OrdinalIgnoreCase));

            var queues = (string[])field.GetValue(null)!;
            Assert.Contains("user.banned", queues);
            Assert.Contains("user.banned.auth", queues);
        }
    }

    [Fact]
    public void SearchConsumer_QueueName_MatchesPublishedQueue()
    {
        var consumerType = typeof(global::SearchService.Messaging.UserBannedConsumer);
        var queueName = consumerType
            .GetField("QueueName", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null) as string;

        Assert.Equal(SearchQueue, queueName);
    }

    private static Type? FindType(string fullName)
    {
        foreach (var assembly in new[]
                 {
                     typeof(global::AuthService.Messaging.RabbitMQPublisher).Assembly,
                     typeof(global::PostService.Messaging.Implementation.UserBannedPublisher).Assembly
                 })
        {
            var type = assembly.GetType(fullName);
            if (type is not null) return type;
        }

        return null;
    }
}
