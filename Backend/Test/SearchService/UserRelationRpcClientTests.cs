using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RabbitMQ.Client;
using SearchService.DTOs;
using SearchService.Messaging.Implementation;
using SearchService.Messaging.Interface;

namespace Test.SearchService;

public class UserRelationRpcClientTests
{
    private readonly Mock<IRpcCaller> _rpc = new();

    [Fact]
    public async Task Block_ReturnsIds_AndSendsUserIdToBlockListQueue()
    {
        var userId = Guid.NewGuid();
        var blocked = new List<Guid> { Guid.NewGuid(), Guid.NewGuid() };
        object? sent = null;
        _rpc.Setup(r => r.CallAsync<BlockListRpcResponse>(
                UserBlockRpcClient.QueueName, It.IsAny<object>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Callback((string _, object req, TimeSpan _, CancellationToken _) => sent = req)
            .ReturnsAsync(new BlockListRpcResponse { IsSuccess = true, UserIds = blocked });

        var result = await new UserBlockRpcClient(_rpc.Object, NullLogger<UserBlockRpcClient>.Instance)
            .GetBlockedUserIdsAsync(userId);

        Assert.Equal(blocked, result);
        Assert.Equal(userId, Assert.IsType<BlockListRpcRequest>(sent).UserId);
    }

    [Fact]
    public async Task Block_ReturnsNull_WhenUserServiceReportsFailure()
    {
        _rpc.Setup(r => r.CallAsync<BlockListRpcResponse>(
                It.IsAny<string>(), It.IsAny<object>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BlockListRpcResponse { IsSuccess = false });

        var result = await new UserBlockRpcClient(_rpc.Object, NullLogger<UserBlockRpcClient>.Instance)
            .GetBlockedUserIdsAsync(Guid.NewGuid());

        Assert.Null(result);
    }

    [Fact]
    public async Task Block_ReturnsNull_OnTimeout()
    {
        _rpc.Setup(r => r.CallAsync<BlockListRpcResponse>(
                It.IsAny<string>(), It.IsAny<object>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BlockListRpcResponse?)null);

        var result = await new UserBlockRpcClient(_rpc.Object, NullLogger<UserBlockRpcClient>.Instance)
            .GetBlockedUserIdsAsync(Guid.NewGuid());

        Assert.Null(result);
    }

    [Fact]
    public async Task Follow_ReturnsIds_FromFollowQueue()
    {
        var userId = Guid.NewGuid();
        var following = new List<Guid> { Guid.NewGuid() };
        object? sent = null;
        _rpc.Setup(r => r.CallAsync<List<Guid>>(
                UserFollowRpcClient.QueueName, It.IsAny<object>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Callback((string _, object req, TimeSpan _, CancellationToken _) => sent = req)
            .ReturnsAsync(following);

        var result = await new UserFollowRpcClient(_rpc.Object).GetFollowingIdsAsync(userId);

        Assert.Equal(following, result);
        Assert.Equal(userId, Assert.IsType<UserFollowRpcRequest>(sent).UserId);
    }

    [Fact]
    public async Task Follow_ReturnsNull_OnTimeout()
    {
        _rpc.Setup(r => r.CallAsync<List<Guid>>(
                It.IsAny<string>(), It.IsAny<object>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((List<Guid>?)null);

        Assert.Null(await new UserFollowRpcClient(_rpc.Object).GetFollowingIdsAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task RpcCaller_ReturnsNull_WhenConnectionDoesNotArriveInTime()
    {
        using var gate = new ManualResetEventSlim(false);
        var caller = new RpcCaller(
            () => { gate.Wait(TimeSpan.FromSeconds(5)); return Mock.Of<IConnection>(); },
            NullLogger<RpcCaller>.Instance);

        var result = await caller.CallAsync<BlockListRpcResponse>(
            "q", new { }, TimeSpan.FromMilliseconds(100));

        gate.Set();
        Assert.Null(result);
    }

    [Fact]
    public async Task RpcCaller_Throws_WhenCallerCancels()
    {
        using var gate = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();
        var caller = new RpcCaller(
            () => { gate.Wait(TimeSpan.FromSeconds(5)); return Mock.Of<IConnection>(); },
            NullLogger<RpcCaller>.Instance);

        cts.CancelAfter(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            caller.CallAsync<BlockListRpcResponse>("q", new { }, TimeSpan.FromSeconds(5), cts.Token));

        gate.Set();
    }
}
