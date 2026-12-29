using ServiceLib.Tests.CoreConfig;

namespace ServiceLib.Tests.Handler;

[NotInParallel]
public class ConfigHandlerSip008SubscriptionTests
{
    private static Config Setup()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        CoreConfigTestFactory.BindAppManagerConfig(config);
        SQLiteHelper.Instance.CreateTable<SubItem>();
        SQLiteHelper.Instance.CreateTable<ProfileItem>();
        return config;
    }

    [Test]
    [Arguments("8388", true)]
    [Arguments("\"8388\"", true)]
    [Arguments("8388", false)]
    [Arguments("\"8388\"", false)]
    public async Task AddBatchServers_ImportsSip008AndKeepsProfilesOnInvalidRefresh(string port, bool useObject)
    {
        var config = Setup();
        var subId = $"sub-{Guid.NewGuid():N}";

        try
        {
            var count = await ConfigHandler.AddBatchServers(config, CreateDocument(port, useObject), subId, true);

            await count.Should().BeEqualTo(1);
            var imported = (await AppManager.Instance.ProfileItems(subId))!.Single();
            await imported.ConfigType.Should().BeEqualTo(EConfigType.Shadowsocks);
            await imported.Address.Should().BeEqualTo("example.invalid");
            await imported.Port.Should().BeEqualTo(8388);
            config.IndexId = imported.IndexId;

            var invalidDocument = CreateDocument("\"bad port\"", useObject);
            var failed = await ConfigHandler.AddBatchServers(config, invalidDocument, subId, true);

            await (failed <= 0).Should().BeTrue();
            var retained = (await AppManager.Instance.ProfileItems(subId))!.Single();
            await retained.IndexId.Should().BeEqualTo(imported.IndexId);
            await config.IndexId.Should().BeEqualTo(imported.IndexId);
        }
        finally
        {
            await ConfigHandler.RemoveServersViaSubid(config, subId, true);
        }
    }

    [Test]
    [Arguments("""{"servers":[""")]
    [Arguments("""[{"server":"example.invalid","server_port":""")]
    [Arguments("""{"servers":[null]}""")]
    [Arguments("""{"version":1,"servers":[]}""")]
    [Arguments("""{"servers":null}""")]
    [Arguments("""{"servers":[{"server":"example.invalid","server_port":"bad","method":"aes-256-gcm","password":"example"}]}""")]
    [Arguments("[]")]
    [Arguments("[null,{}]")]
    [Arguments("""[{"server_port":8388,"method":"aes-256-gcm","password":"example"}]""")]
    [Arguments("""[{"server":"example.invalid","server_port":65536,"method":"aes-256-gcm","password":"example"}]""")]
    [Arguments("""[{"server":"example.invalid","server_port":8388,"method":"aes-256-gcm","password":""}]""")]
    public async Task CustomCore_InvalidSip008KeepsCustomArrayAndActiveProfile(string invalid)
    {
        var config = Setup();
        var sub = new SubItem { Id = Guid.NewGuid().ToString(), CustomCoreType = ECoreType.Xray };
        await SQLiteHelper.Instance.InsertAsync(sub);
        const string custom = """
            [
              {"remarks":"first","inbounds":[],"outbounds":[{"tag":"direct","protocol":"freedom","settings":{}}]},
              {"remarks":"second","inbounds":[],"outbounds":[{"tag":"block","protocol":"blackhole","settings":{}}]}
            ]
            """;
        try
        {
            await (await ConfigHandler.AddBatchServers(config, custom, sub.Id, true)).Should().BeEqualTo(2);
            var old = (await AppManager.Instance.ProfileItems(sub.Id))!;
            var active = old.Single(row => row.Remarks == "second");
            config.IndexId = active.IndexId;

            var result = await ConfigHandler.AddBatchServers(config, invalid, sub.Id, true);

            await (result <= 0).Should().BeTrue();
            await config.IndexId.Should().BeEqualTo(active.IndexId);
            var retained = (await AppManager.Instance.ProfileItems(sub.Id))!;
            await retained.Count.Should().BeEqualTo(2);
            foreach (var row in old)
            {
                await retained.Should().Contain(item => item.IndexId == row.IndexId && item.ConfigType == EConfigType.Custom);
                await File.Exists(Utils.GetConfigPath(row.Address)).Should().BeTrue();
            }
        }
        finally
        {
            await ConfigHandler.RemoveServersViaSubid(config, sub.Id, true);
            await SQLiteHelper.Instance.DeleteAsync(sub);
        }
    }

    [Test]
    [Arguments("""{"dns":{"servers":["localhost"]},"outbounds":[{"protocol":"freedom"}]}""")]
    [Arguments("dns:\n  servers:\n    - localhost")]
    [Arguments("[dns]\nservers=localhost")]
    public async Task CustomCore_PreservesRawConfigurationImport(string custom)
    {
        var config = Setup();
        var sub = new SubItem { Id = Guid.NewGuid().ToString(), CustomCoreType = ECoreType.Xray };
        await SQLiteHelper.Instance.InsertAsync(sub);
        try
        {
            await (await ConfigHandler.AddBatchServers(config, custom, sub.Id, true)).Should().BeEqualTo(1);
            var profile = (await AppManager.Instance.ProfileItems(sub.Id))!.Single();
            await profile.ConfigType.Should().BeEqualTo(EConfigType.Custom);
            var saved = await File.ReadAllTextAsync(Utils.GetConfigPath(profile.Address));
            await saved.Should().BeEqualTo(custom);
            var rejected = await ConfigHandler.AddBatchServers(config, "\uFEFF <!DOCTYPE html><html>503</html>", sub.Id, true);
            await (rejected <= 0).Should().BeTrue();
            await (await AppManager.Instance.ProfileItems(sub.Id))!.Single().IndexId.Should().BeEqualTo(profile.IndexId);
            await File.ReadAllText(Utils.GetConfigPath(profile.Address)).Should().BeEqualTo(custom);
        }
        finally
        {
            await ConfigHandler.RemoveServersViaSubid(config, sub.Id, true);
            await SQLiteHelper.Instance.DeleteAsync(sub);
        }
    }

    [Test]
    [Arguments("")]
    [Arguments("\"server\":\"   \",")]
    public async Task AddBatchServers_MissingAddressKeepsActiveSubscription(string address)
    {
        var config = Setup();
        var subId = Guid.NewGuid().ToString();
        try
        {
            await ConfigHandler.AddBatchServers(config, CreateDocument("8388", false), subId, true);
            var old = (await AppManager.Instance.ProfileItems(subId))!.Single();
            config.IndexId = old.IndexId;
            var invalid = CreateDocument("8388", false).Replace("\"server\":\"example.invalid\",", address);

            var count = await ConfigHandler.AddBatchServers(config, invalid, subId, true);

            var retained = (await AppManager.Instance.ProfileItems(subId))!.Single();
            await retained.IndexId.Should().BeEqualTo(old.IndexId);
            await config.IndexId.Should().BeEqualTo(old.IndexId);
            await (count <= 0).Should().BeTrue();
        }
        finally
        {
            await ConfigHandler.RemoveServersViaSubid(config, subId, true);
        }
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task AddBatchServers_AutoDedupOnlyRemovesSubscriptionCopies(bool keepOlder)
    {
        var config = Setup();
        config.GuiItem.KeepOlderDedupl = keepOlder;
        config.GuiItem.DeduplicateAfterSubscriptionUpdate = true;
        var subId = Guid.NewGuid().ToString();
        var document = CreateDocument("8388", false);
        try
        {
            await ConfigHandler.AddBatchServers(config, document, subId, false);
            var manual = (await AppManager.Instance.ProfileItems(subId))!.Single();
            await ConfigHandler.AddBatchServers(config, $"{document[..^1]},{document[1..]}", subId, true);

            var rows = (await AppManager.Instance.ProfileItems(subId))!;
            await rows.Single(row => row.IndexId == manual.IndexId).IsSub.Should().BeFalse();
            await rows.Count(row => row.IsSub).Should().BeEqualTo(1);
            await (await ConfigHandler.DedupServerList(config, subId)).Should().BeEqualTo((2, 1));
        }
        finally
        {
            await ConfigHandler.RemoveServersViaSubid(config, subId, false);
        }
    }

    [Test]
    public async Task AddBatchServers_RetainsActiveAndStatisticsByMatchPriority()
    {
        var config = Setup();
        config.GuiItem.EnableStatistics = true;
        config.GuiItem.DeduplicateAfterSubscriptionUpdate = false;
        SQLiteHelper.Instance.CreateTable<ServerStatItem>();
        var subId = Guid.NewGuid().ToString();
        var stats = StatisticsManager.Instance;
        var field = typeof(StatisticsManager).GetField("_stats", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var stored = (ConcurrentDictionary<string, ServerStatItem>)field.GetValue(stats)!;
        var seeded = new List<string>();
        try
        {
            var original = Document(("same", "one"), ("same", "two"), ("same", "three"), ("old", "ſ"), ("old", "s"));
            await ConfigHandler.AddBatchServers(config, original, subId, true);
            var old = (await AppManager.Instance.ProfileItems(subId))!;
            config.IndexId = old.Single(row => row.Password == "s").IndexId;
            foreach (var row in old.Where(row => row.Password != "three"))
            {
                seeded.Add(row.IndexId);
                stored[row.IndexId] = new ServerStatItem
                {
                    IndexId = row.IndexId,
                    TotalDown = row.Password switch { "one" => 11, "two" => 22, "ſ" => 33, "s" => 44, _ => 0 },
                };
            }

            var updated = Document(("same", "three"), ("same", "two"), ("same", "TWO"),
                ("new", "TWO"), ("new", "ſ"), ("new", "S"));
            await ConfigHandler.AddBatchServers(config, updated, subId, true);
            var rows = (await AppManager.Instance.ProfileItems(subId))!;
            await rows.Count.Should().BeEqualTo(6);
            await rows.Single(row => row.IndexId == config.IndexId).Password.Should().BeEqualTo("S");
            // An exact match without statistics must not inherit another profile's traffic.
            await Traffic("same", "three").Should().BeNull();
            await Traffic("same", "two").Should().BeEqualTo(22L);
            await Traffic("same", "TWO").Should().BeEqualTo(11L);
            await Traffic("new", "TWO").Should().BeNull();
            await Traffic("new", "ſ").Should().BeEqualTo(33L);
            await Traffic("new", "S").Should().BeEqualTo(44L);

            long? Traffic(string name, string password)
            {
                var row = rows.Single(row => row.Remarks == name && row.Password == password);
                return stats.ServerStat.SingleOrDefault(stat => stat.IndexId == row.IndexId)?.TotalDown;
            }
        }
        finally
        {
            foreach (var id in seeded.Concat(await AppManager.Instance.ProfileItemIndexes(subId) ?? []))
            {
                if (stored.TryRemove(id, out var clone))
                {
                    await SQLiteHelper.Instance.DeleteAsync(clone);
                }
            }
            await ConfigHandler.RemoveServersViaSubid(config, subId, true);
        }

        static string Document(params (string Name, string Password)[] items) =>
            JsonSerializer.Serialize(items.Select(item => new
            {
                server = "example.invalid", server_port = 8388, method = "aes-256-gcm", remarks = item.Name, password = item.Password,
            }));
    }

    [Test]
    public async Task UpdateServerStat_QueuedTrafficBelongsToProfileActiveAtReceipt()
    {
        var config = Setup();
        SQLiteHelper.Instance.CreateTable<ServerStatItem>();
        var manager = new StatisticsManager();
        await manager.Init(config, _ => Task.CompletedTask);
        var original = Guid.NewGuid().ToString();
        var next = Guid.NewGuid().ToString();
        var sample = new ServerSpeedItem { ProxyDown = 42 };
        var field = typeof(StatisticsManager).GetField("_writeGate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var gate = (SemaphoreSlim)field.GetValue(manager)!;
        try
        {
            config.IndexId = original;
            Task queued;
            await gate.WaitAsync();
            try
            {
                queued = manager.UpdateServerStat(sample);
                config.IndexId = next;
            }
            finally
            {
                gate.Release();
            }
            await queued;

            await sample.IndexId.Should().BeEqualTo(original);
            var stored = manager.ServerStat.Single();
            await stored.IndexId.Should().BeEqualTo(original);
            await stored.TotalDown.Should().BeEqualTo(42L);
        }
        finally
        {
            await SQLiteHelper.Instance.ExecuteAsync("DELETE FROM ServerStatItem WHERE IndexId IN (?, ?)", original, next);
        }
    }

    [Test]
    public async Task CloneStatistics_PreservesTrafficReceivedDuringActiveProfileChange()
    {
        var config = Setup();
        SQLiteHelper.Instance.CreateTable<ServerStatItem>();
        var manager = new StatisticsManager();
        await manager.Init(config, _ => Task.CompletedTask);
        var source = Guid.NewGuid().ToString();
        var target = Guid.NewGuid().ToString();
        try
        {
            config.IndexId = source;
            await manager.UpdateServerStat(new ServerSpeedItem { ProxyUp = 100, ProxyDown = 200 });
            config.IndexId = target;
            await manager.UpdateServerStat(new ServerSpeedItem { ProxyUp = 5, ProxyDown = 7 });
            await Task.WhenAll(manager.CloneServerStatItems([(source, target)]),
                manager.UpdateServerStat(new ServerSpeedItem { ProxyUp = 1, ProxyDown = 2 }));
            await manager.SaveTo();

            var active = manager.ServerStat.Single(row => row.IndexId == target);
            await active.TotalUp.Should().BeEqualTo(106L);
            await active.TotalDown.Should().BeEqualTo(209L);
            var saved = await SQLiteHelper.Instance.TableAsync<ServerStatItem>().FirstAsync(row => row.IndexId == target);
            await saved.TodayUp.Should().BeEqualTo(106L);
            await saved.TodayDown.Should().BeEqualTo(209L);
            await manager.ServerStat.Single(row => row.IndexId == source).TotalUp.Should().BeEqualTo(100L);
        }
        finally
        {
            await SQLiteHelper.Instance.ExecuteAsync("DELETE FROM ServerStatItem WHERE IndexId IN (?, ?)", source, target);
        }
    }

    [Test]
    public async Task InvalidSubscription_DoesNotDiscloseBodyInMessagesOrLog()
    {
        var config = Setup();
        const string body = "private-response-marker!";
        var messages = new List<string>();
        Func<bool, string, Task> notify = (_, text) =>
        {
            messages.Add(text);
            return Task.CompletedTask;
        };
        var previous = NLog.LogManager.Configuration;
        var target = new NLog.Targets.MemoryTarget { Layout = "${message}" };
        var logging = new NLog.Config.LoggingConfiguration();
        logging.AddRuleForAllLevels(target);
        try
        {
            NLog.LogManager.Configuration = logging;
            var success = await SubscriptionHandler.ProcessDownloadResult(config, Guid.NewGuid().ToString(), body, "group->", notify);
            await success.Should().BeFalse();
            await messages.Any(message => message.Contains(ResUI.MsgFailedImportSubscription)).Should().BeTrue();
            await messages.Concat(target.Logs).Any(message => message.Contains(body)).Should().BeFalse();
        }
        finally
        {
            NLog.LogManager.Configuration = previous;
        }
    }

    [Test]
    public async Task ResolveSip008_SkipsNullMissingAddressAndInvalidPort()
    {
        const string document = """
            {"version":1,"servers":[
                null,
                {"server":" ","server_port":8388,"method":"aes-256-gcm","password":"example"},
                {"server":"invalid.example","server_port":65536,"method":"aes-256-gcm","password":"example"},
                {"server":"valid.example","server_port":8388,"method":"aes-256-gcm","password":"example"}
            ]}
            """;

        var resolved = ShadowsocksFmt.ResolveSip008(document);

        await resolved.Should().NotBeNull();
        await resolved!.Should().HaveCount(1);
        await resolved[0].Address.Should().BeEqualTo("valid.example");
        await resolved[0].Port.Should().BeEqualTo(8388);
    }

    [Test]
    [Arguments(true, true)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(false, false)]
    public async Task SubscriptionCycle_RejectsBrokenRefreshThenRecoversWithTrafficAndManualProfile(
        bool objectFormat, bool keepOlder)
    {
        var config = Setup();
        config.GuiItem.DeduplicateAfterSubscriptionUpdate = true;
        config.GuiItem.KeepOlderDedupl = keepOlder;
        config.GuiItem.EnableStatistics = true;
        var db = SQLiteHelper.Instance;
        db.CreateTable<ServerStatItem>();
        var id = Guid.NewGuid().ToString();
        var cache = (ConcurrentDictionary<string, ServerStatItem>)typeof(StatisticsManager)
            .GetField("_stats", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(StatisticsManager.Instance)!;
        var tracked = new HashSet<string>();
        var messages = new List<string>();
        Task<bool> Refresh(string body) => SubscriptionHandler.ProcessDownloadResult(config, id, body, "test",
            (_, text) => { messages.Add(text); return Task.CompletedTask; });
        var chainId = Guid.NewGuid().ToString();
        try
        {
            await ConfigHandler.AddBatchServers(config, CreateDocument("8389", false), id, false);
            var manual = (await AppManager.Instance.ProfileItems(id))!.Single();
            await (await Refresh(CreateDocument("8388", objectFormat))).Should().BeTrue();
            var original = (await AppManager.Instance.ProfileItems(id))!.Single(p => p.IsSub);
            config.IndexId = original.IndexId;
            tracked.Add(original.IndexId);
            cache[original.IndexId] = new ServerStatItem { IndexId = original.IndexId, TotalDown = 123 };
            await db.InsertAsync(cache[original.IndexId]);
            var chain = CoreConfigTestFactory.CreateProxyChainNode(ECoreType.Xray, chainId, "chain",
                [manual.IndexId, original.IndexId]);
            await db.InsertAsync(chain);

            const string broken = """{"servers":[{"remarks":"private-marker","server_port":""";
            await (await Refresh(broken)).Should().BeFalse();
            await messages.Any(m => m.Contains("private-marker")).Should().BeFalse();
            await config.IndexId.Should().BeEqualTo(original.IndexId);
            var stored = await AppManager.Instance.GetProfileItem(chain.IndexId);
            var children = await GroupProfileManager.GetChildProfileItemsByProtocolExtra(stored!.GetProtocolExtra());
            await children.Select(p => p.IndexId).SequenceEqual([manual.IndexId, original.IndexId]).Should().BeTrue();
            var xray = CoreConfigTestFactory.CreateContext(config, stored!, ECoreType.Xray);
            xray.AllProxiesMap[chainId] = stored!;
            foreach (var child in children)
            {
                xray.AllProxiesMap[child.IndexId] = child;
            }
            var fallback = new CoreConfigV2rayService(xray).GenerateClientConfigContent();
            await fallback.Success.Should().BeTrue();
            var output = JsonUtils.Deserialize<V2rayConfig>(fallback.Data!.ToString())!;
            var hops = output.outbounds.Where(o => o.protocol == "shadowsocks").ToList();
            await hops.Count.Should().BeEqualTo(2);
            var dialer = hops.Single(o => o.tag == Global.ProxyTag).streamSettings?.sockopt?.dialerProxy;
            await hops.Any(o => o.tag != Global.ProxyTag && o.tag == dialer).Should().BeTrue();

            var doc = CreateDocument("\"8388\"", false);
            await (await Refresh($"{doc[..^1]},{doc[1..]}")).Should().BeTrue();
            var rows = (await AppManager.Instance.ProfileItems(id))!;
            await rows.Count.Should().BeEqualTo(2);
            await rows.Single(p => !p.IsSub).IndexId.Should().BeEqualTo(manual.IndexId);
            var active = rows.Single(p => p.IsSub);
            await active.IndexId.Should().BeEqualTo(original.IndexId);
            var refreshed = await GroupProfileManager.GetChildProfileItemsByProtocolExtra(stored!.GetProtocolExtra());
            await refreshed.Select(p => p.IndexId).SequenceEqual([manual.IndexId, active.IndexId]).Should().BeTrue();
            await config.IndexId.Should().BeEqualTo(active.IndexId);
            var dynamicGroup = await GroupProfileManager.GetChildProfileItemsByProtocolExtra(
                new ProtocolExtraItem { SubChildItems = id });
            await dynamicGroup.Any(p => p.IndexId == active.IndexId).Should().BeTrue();
            await cache[active.IndexId].TotalDown.Should().BeEqualTo(123L);
            var saved = await db.TableAsync<ServerStatItem>().FirstAsync(s => s.IndexId == active.IndexId);
            await saved.TotalDown.Should().BeEqualTo(123L);

            config.TunModeItem.EnableTun = true;
            var context = CoreConfigTestFactory.CreateContext(config, active, ECoreType.sing_box) with
            {
                IsTunEnabled = true,
            };
            var result = new CoreConfigSingboxService(context).GenerateClientConfigContent();
            await result.Success.Should().BeTrue().Because($"config generation: {result.Msg}");
            var generated = JsonUtils.Deserialize<SingboxConfig>(result.Data!.ToString())!;
            await generated.inbounds.Any(i => i.type == "tun").Should().BeTrue();
            await generated.outbounds.Any(o => o.type == "shadowsocks" && o.server_port == 8388).Should().BeTrue();
            await generated.route.rules.Any(r => r.action == "hijack-dns").Should().BeTrue();
        }
        finally
        {
            await db.ExecuteAsync("DELETE FROM ProfileItem WHERE IndexId = ?", chainId);
            foreach (var key in tracked.Union(await AppManager.Instance.ProfileItemIndexes(id) ?? []))
            {
                cache.TryRemove(key, out _);
                await db.ExecuteAsync("DELETE FROM ServerStatItem WHERE IndexId = ?", key);
            }
            await db.ExecuteAsync("DELETE FROM ProfileItem WHERE Subid = ?", id);
        }
    }

    [Test]
    public async Task MultipleSources_FilterAndRollbackPreserveOfflineStatistics()
    {
        var config = Setup();
        config.GuiItem.EnableStatistics = false;
        config.GuiItem.DisplayRealTimeSpeed = false;
        var db = SQLiteHelper.Instance;
        db.CreateTable<ServerStatItem>();
        var sub = new SubItem { Id = Guid.NewGuid().ToString(), Filter = "^KEEP$" };
        await db.InsertAsync(sub);
        var key = "";
        string Source(string name, string port) => CreateDocument(port, true)
            .Replace("\"server\":", $"\"remarks\":\"{name}\",\"server\":");
        Task<bool> Refresh(params string[] data) =>
            SubscriptionHandler.ProcessSources(config, sub.Id, [.. data], "test", (_, _) => Task.CompletedTask);
        try
        {
            var first = Source("KEEP", "8388");
            var second = Source("KEEP", "8389");
            await (await Refresh(first, Source("DROP", "8390"))).Should().BeTrue();
            key = (await AppManager.Instance.ProfileItems(sub.Id))!.Single().IndexId;
            await db.InsertAsync(new ServerStatItem { IndexId = key, TotalUp = 123 });
            await (await Refresh(second, "")).Should().BeFalse();
            await (await Refresh(second, "{\"servers\":[]}")).Should().BeFalse();
            await (await Refresh(Source("DROP", "8388"))).Should().BeFalse();
            await (await AppManager.Instance.ProfileItems(sub.Id))!.Single().IndexId.Should().BeEqualTo(key);
            await (await Refresh(second, first)).Should().BeTrue();
            var rows = (await AppManager.Instance.ProfileItems(sub.Id))!;
            await rows.Count.Should().BeEqualTo(2);
            await rows.Single(p => p.Port == 8388).IndexId.Should().BeEqualTo(key);
            var other = rows.Single(p => p.Port == 8389).IndexId;
            var stats = await db.TableAsync<ServerStatItem>().Where(s => s.IndexId == key || s.IndexId == other).ToListAsync();
            await stats.Single().TotalUp.Should().BeEqualTo(123L);
        }
        finally
        {
            await db.ExecuteAsync("DELETE FROM ServerStatItem WHERE IndexId = ?", key);
            await db.ExecuteAsync("DELETE FROM ProfileItem WHERE Subid = ?", sub.Id);
            await db.DeleteAsync(sub);
        }
    }

    private static string CreateDocument(string port, bool useObject)
    {
        var server = $$"""
            {"server":"example.invalid","server_port":{{port}},"method":"aes-256-gcm","password":"example"}
            """;
        return useObject ? $$"""{"version":1,"servers":[{{server}}]}""" : $"[{server}]";
    }
}
