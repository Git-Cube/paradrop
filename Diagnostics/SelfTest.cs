using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using paradrop.Models;
using paradrop.Services;

namespace paradrop.Diagnostics;

/// <summary>
/// 无界面自检：在本机回环地址上验证“接收服务 + 发送客户端 + UDP 发现”的完整链路。
/// 运行方式：dotnet run -- --selftest
/// </summary>
public static class SelfTest
{
    private static readonly List<string> Log = new();

    public static int Run()
    {
        var logPath = Path.Combine(Path.GetTempPath(), "paradrop-selftest.log");
        try
        {
            RunAsync().GetAwaiter().GetResult();
            Write("SELFTEST PASSED");
            Finish(logPath);
            return 0;
        }
        catch (Exception ex)
        {
            Write("SELFTEST FAILED: " + ex);
            Finish(logPath);
            return 1;
        }
    }

    private static void Finish(string logPath)
    {
        try
        {
            File.WriteAllLines(logPath, Log);
        }
        catch
        {
            // 日志写入失败不影响结果。
        }
    }

    private static async Task RunAsync()
    {
        var receiveDir = CreateTempDir("receive");
        var sourceDir = CreateTempDir("source");

        try
        {
            var textReceived = new TaskCompletionSource<ReceiveCompleted>(TaskCreationOptions.RunContinuationsAsynchronously);
            var fileReceived = new TaskCompletionSource<ReceiveCompleted>(TaskCreationOptions.RunContinuationsAsynchronously);
            var folderReceived = new TaskCompletionSource<ReceiveCompleted>(TaskCreationOptions.RunContinuationsAsynchronously);
            var progressSeen = false;

            using var server = new TransferServer(receiveDir);
            server.ReceiveProgress += _ => progressSeen = true;
            server.ReceiveCompleted += item =>
            {
                if (item.IsFolder)
                    folderReceived.TrySetResult(item);
                else if (item.IsText)
                    textReceived.TrySetResult(item);
                else
                    fileReceived.TrySetResult(item);
            };
            server.Start();
            Write($"接收服务已启动，端口 {server.Port}");

            var peer = new Peer
            {
                Id = "loopback",
                Name = "self-test",
                Ip = IPAddress.Loopback.ToString(),
                Port = server.Port,
            };

            // 1. 文本
            const string text = "你好，Paradrop！第二行。";
            var textOutcome = await TransferClient.SendTextAsync(peer, text, "client", "selftest-client", null, CancellationToken.None);
            Assert(textOutcome.Success, "文本发送成功");
            var textResult = await WithTimeoutAsync(textReceived.Task, TimeSpan.FromSeconds(10), "等待文本接收超时");
            Assert(textResult.Text == text, "接收到的文本与发送内容一致");
            Write("文本发送/接收通过");

            // 2. 文件
            var payload = new byte[3 * 1024 * 1024 + 17];
            new Random(2026).NextBytes(payload);
            var sourceFile = Path.Combine(sourceDir, "payload.bin");
            await File.WriteAllBytesAsync(sourceFile, payload);

            var sendProgress = 0.0;
            var fileOutcome = await TransferClient.SendFileAsync(
                peer, sourceFile, "client", "selftest-client", p => sendProgress = p, CancellationToken.None);
            Assert(fileOutcome.Success, "文件发送成功");
            Assert(sendProgress >= 0.999, "发送进度到达 100%");
            Assert(progressSeen, "收到接收进度事件");

            var fileResult = await WithTimeoutAsync(fileReceived.Task, TimeSpan.FromSeconds(30), "等待文件接收超时");
            Assert(fileResult.SavedPath is not null && File.Exists(fileResult.SavedPath), "文件已保存到接收目录");
            var savedBytes = await File.ReadAllBytesAsync(fileResult.SavedPath!);
            Assert(savedBytes.Length == payload.Length && savedBytes.SequenceEqual(payload), "接收到的文件内容一致");
            Write($"文件发送/接收通过（{savedBytes.Length} 字节）");

            // 3. 同名文件自动改名
            var secondOutcome = await TransferClient.SendFileAsync(
                peer, sourceFile, "client", "selftest-client", null, CancellationToken.None);
            Assert(secondOutcome.Success, "第二次发送同名文件成功");
            Assert(secondOutcome.SavedPath != fileResult.SavedPath, "同名文件已自动重命名");

            // 4. 文件夹（含子目录、空目录）
            var folderRoot = Path.Combine(sourceDir, "selftest-folder");
            Directory.CreateDirectory(Path.Combine(folderRoot, "sub", "deep"));
            Directory.CreateDirectory(Path.Combine(folderRoot, "empty"));
            await File.WriteAllTextAsync(Path.Combine(folderRoot, "root.txt"), "alpha");
            await File.WriteAllBytesAsync(Path.Combine(folderRoot, "sub", "nested.bin"), new byte[] { 1, 2, 3, 4, 5 });
            await File.WriteAllTextAsync(Path.Combine(folderRoot, "sub", "deep", "leaf.txt"), "charlie");

            long reportedTotal = 0;
            var folderProgress = 0.0;
            var folderOutcome = await TransferClient.SendFolderAsync(
                peer, folderRoot, "client", "selftest-client",
                total => reportedTotal = total,
                p => folderProgress = p,
                CancellationToken.None);
            Assert(folderOutcome.Success, "文件夹发送成功");
            Assert(reportedTotal > 0, "发送前已统计出文件夹总大小");
            Assert(folderProgress >= 0.999, "文件夹发送进度到达 100%");

            var folderResult = await WithTimeoutAsync(folderReceived.Task, TimeSpan.FromSeconds(30), "等待文件夹接收超时");
            Assert(folderResult.SavedPath is not null && Directory.Exists(folderResult.SavedPath), "文件夹已保存到接收目录");
            var savedFolder = folderResult.SavedPath!;
            Assert(File.ReadAllText(Path.Combine(savedFolder, "root.txt")) == "alpha", "根目录文件内容一致");
            Assert(File.ReadAllText(Path.Combine(savedFolder, "sub", "deep", "leaf.txt")) == "charlie", "嵌套子目录文件内容一致");
            Assert(Directory.Exists(Path.Combine(savedFolder, "empty")), "空目录已保留");
            Write("文件夹发送/接收通过");

            // 5. UDP 发现（使用独立端口，避免与正在运行的实例抢包）
            var discoveryPort = GetFreeUdpPort();
            using var discovery = new DiscoveryService(server.Port, "self-test", "selftest-discovery", discoveryPort);
            var discovered = new TaskCompletionSource<Peer>(TaskCreationOptions.RunContinuationsAsynchronously);
            discovery.PeerUpdated += p => discovered.TrySetResult(p);
            discovery.Start();

            var beaconJson = "{\"app\":\"paradrop\",\"v\":1,\"id\":\"fake-peer-id\",\"name\":\"fake-peer\",\"port\":48600,\"os\":\"test\"}";
            using var udp = new UdpClient();
            await udp.SendAsync(
                Encoding.UTF8.GetBytes(beaconJson),
                new IPEndPoint(IPAddress.Loopback, discoveryPort));

            var discoveredPeer = await WithTimeoutAsync(discovered.Task, TimeSpan.FromSeconds(5), "等待 UDP 发现超时");
            Assert(discoveredPeer.Name == "fake-peer", "UDP 发现解析出的设备名正确");
            Assert(discoveredPeer.Port == 48600, "UDP 发现解析出的端口正确");

            // 6. 发现端口候选：指定端口应被采纳；广播目标应覆盖全部候选端口
            Assert(discovery.ListeningPort == discoveryPort, "发现服务绑定到指定端口");
            Assert(discovery.IsReceiving, "发现服务处于可接收状态");

            var candidatePorts = Protocol.DiscoveryPorts;
            var targets = DiscoveryService.BuildBroadcastTargets(candidatePorts);
            Assert(targets.Count >= candidatePorts.Length, "广播目标包含全部候选端口");
            Assert(candidatePorts.All(port => targets.Any(t => t.Port == port)), "每个候选端口都有对应的广播目标");
            Assert(targets.Any(t => t.Address.Equals(IPAddress.Broadcast)), "广播目标包含全网广播地址");

            // 7. 网卡 / 网段判断（用合成网卡，结果与真实环境无关）
            var synthetic = new NetworkAdapter("test", "以太网", "192.168.1.5", "255.255.255.0");
            Assert(synthetic.Contains("192.168.1.9"), "同网段地址判定为同一局域网");
            Assert(!synthetic.Contains("192.168.2.9"), "不同网段地址被排除");
            Assert(synthetic.SubnetText == "192.168.1.0/24", "网段文本计算正确");

            var pinnedTargets = DiscoveryService.BuildPinnedTargets(synthetic, new[] { 48565, 48575 });
            Assert(pinnedTargets.Count == 4, "指定网卡时同时发定向广播与全网广播");
            Assert(pinnedTargets.Count(t => t.Address.ToString() == "192.168.1.255") == 2,
                "定向广播覆盖全部候选端口");
            Assert(pinnedTargets.Count(t => t.Address.Equals(IPAddress.Broadcast)) == 2,
                "全网广播覆盖全部候选端口");
            Assert(pinnedTargets.All(t => t.Port is 48565 or 48575), "指定网卡时仍覆盖全部候选端口");

            // 8. 同一设备从两个地址发信标：首选地址不来回跳，候选地址都记录
            using (var udpSecond = new UdpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0)))
            {
                for (var i = 0; i < 3; i++)
                {
                    await udp.SendAsync(Encoding.UTF8.GetBytes(beaconJson), new IPEndPoint(IPAddress.Loopback, discoveryPort));
                    await udpSecond.SendAsync(Encoding.UTF8.GetBytes(beaconJson), new IPEndPoint(IPAddress.Loopback, discoveryPort));
                }
            }

            await Task.Delay(400);
            var candidates = discoveredPeer.CandidateAddresses();
            Assert(candidates.Contains("127.0.0.1") && candidates.Contains("127.0.0.2"), "同一设备的多来源地址都被记录");
            Assert(discoveredPeer.Ip == "127.0.0.1", "首选地址保持稳定，不随信标来回跳");
            Write("UDP 设备发现通过");

            // 9. 指定网卡时只接受同一网段的信标（用本机真实网卡做过滤基准，回环来源应被忽略）
            var realAdapter = NetworkInfo.GetAdapters().FirstOrDefault();
            if (realAdapter is not null)
            {
                var pinnedPort = GetFreeUdpPort();
                using var pinnedDiscovery = new DiscoveryService(
                    server.Port, "self-test", "selftest-pinned", pinnedPort, realAdapter.Ipv4);
                var pinnedSeen = false;
                pinnedDiscovery.PeerUpdated += _ => pinnedSeen = true;
                pinnedDiscovery.Start();

                using var udpOther = new UdpClient();
                await udpOther.SendAsync(
                    Encoding.UTF8.GetBytes(beaconJson),
                    new IPEndPoint(IPAddress.Loopback, pinnedPort));
                await Task.Delay(600);

                Assert(!pinnedSeen, "指定网卡时忽略来自其它网段的信标");
                Assert(pinnedDiscovery.PinnedInterfaceIp == realAdapter.Ipv4, "发现服务绑定到指定网卡");
                Write("指定局域网的发现过滤通过");
            }
        }
        finally
        {
            TryDelete(receiveDir);
            TryDelete(sourceDir);
        }
    }

    private static int GetFreeUdpPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private static string CreateTempDir(string suffix)
    {
        var path = Path.Combine(Path.GetTempPath(), "paradrop-selftest", suffix, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task<T> WithTimeoutAsync<T>(Task<T> task, TimeSpan timeout, string message)
    {
        var delay = Task.Delay(timeout);
        var completed = await Task.WhenAny(task, delay);
        if (completed != task)
            throw new TimeoutException(message);
        return await task;
    }

    private static void Assert(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException("检查失败：" + description);
        Write("  ✓ " + description);
    }

    private static void Write(string line)
    {
        Log.Add(line);
        Console.WriteLine(line);
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // 清理失败不影响自检结果。
        }
    }
}
