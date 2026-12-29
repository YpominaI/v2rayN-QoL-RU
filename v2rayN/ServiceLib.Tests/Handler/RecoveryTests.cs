namespace ServiceLib.Tests.Handler;

public class RecoveryTests
{
    [Test]
    public async Task Restore_RollsBackEarlierWritesAndKeepsPreviousArchiveOnBackupFailure()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var zip = Path.Combine(root.FullName, "backup.zip");
            var target = root.CreateSubdirectory("live").FullName;
            var settings = Path.Combine(target, Global.ConfigFileName);
            File.WriteAllText(settings, "{\"old\":true}");
            var blocked = Path.Combine(target, "other");
            Directory.CreateDirectory(blocked);
            using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (var name in new[] { Global.ConfigFileName, "other" })
                {
                    using var writer = new StreamWriter(archive.CreateEntry($"backup/guiConfigs/{name}").Open());
                    writer.Write("{}");
                }
            }
            var expected = File.ReadAllBytes(zip);
            await FileUtils.CreateFromDirectory(Path.Combine(target, "missing"), zip).Should().BeFalse();
            await File.ReadAllBytes(zip).SequenceEqual(expected).Should().BeTrue();
            Task<bool> Restore() => FileUtils.ExtractAsync(zip, target, "", () => Task.FromResult(true));
            await (await Restore()).Should().BeFalse();
            await File.ReadAllText(settings).Should().BeEqualTo("{\"old\":true}");
            Directory.Delete(blocked);
            if (OperatingSystem.IsWindows())
            {
                File.WriteAllText(blocked, "locked");
                using (File.Open(blocked, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    await (await Restore()).Should().BeFalse();
                    await File.ReadAllText(settings).Should().BeEqualTo("{\"old\":true}");
                }
                await File.ReadAllText(blocked).Should().BeEqualTo("locked");
            }
            await (await Restore()).Should().BeTrue();
            await File.ReadAllText(settings).Should().BeEqualTo("{}");
            await File.ReadAllText(blocked).Should().BeEqualTo("{}");
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public async Task DnsFallback_OnlyUsesEnabledUnrestrictedFinalRule()
    {
        var proxy = new RulesItem { OutboundTag = Global.ProxyTag };
        var direct = new RulesItem { OutboundTag = Global.DirectTag, Enabled = false };
        await DnsFallback.IsDirect([proxy, direct]).Should().BeFalse();
        direct.Enabled = true;
        proxy.Enabled = false;
        await DnsFallback.IsDirect([direct, proxy]).Should().BeTrue();
        direct.InboundTag = ["tun"];
        await DnsFallback.IsDirect([direct]).Should().BeFalse();
        direct.InboundTag = [];
        direct.Protocol = ["http"];
        await DnsFallback.IsDirect([direct]).Should().BeFalse();
    }

    [Test]
    public async Task CounterReset_OnlyResetsAffectedDirections()
    {
        var delta = StatisticsXrayService.Difference(
            new() { ProxyUp = 1, DirectUp = 200, DirectDown = 2 },
            new() { ProxyUp = 100, DirectUp = 180, DirectDown = 10 });
        await delta.ProxyUp.Should().BeEqualTo(1L);
        await delta.ProxyDown.Should().BeEqualTo(0L);
        await delta.DirectUp.Should().BeEqualTo(20L);
        await delta.DirectDown.Should().BeEqualTo(2L);
    }

    [Test]
    [NotInParallel]
    public async Task AutoRefresh_SkipsDisabledSubscriptionsAndRetriesOverdueOnes()
    {
        var db = SQLiteHelper.Instance;
        db.CreateTable<SubItem>();
        var sub = new SubItem { Id = Guid.NewGuid().ToString(), Enabled = false, AutoUpdateInterval = 2, UpdateTime = 10 };
        await db.InsertAsync(sub);
        try
        {
            await TaskManager.IsDue(sub, 130).Should().BeFalse();
            await TaskManager.RecordRefresh(sub.Id, 130, true);
            await (await AppManager.Instance.GetSubItem(sub.Id))!.UpdateTime.Should().BeEqualTo(10L);
            sub.Enabled = true;
            await db.ReplaceAsync(sub);
            await TaskManager.IsDue(sub, 129).Should().BeFalse();
            await TaskManager.IsDue(sub, 130).Should().BeTrue();
            await TaskManager.RecordRefresh(sub.Id, 130, false);
            await TaskManager.IsDue((await AppManager.Instance.GetSubItem(sub.Id))!, 190).Should().BeTrue();
            await TaskManager.RecordRefresh(sub.Id, 190, true);
            await (await AppManager.Instance.GetSubItem(sub.Id))!.UpdateTime.Should().BeEqualTo(190L);
        }
        finally
        {
            await db.DeleteAsync(sub);
        }
    }

    [Test]
    [Arguments("none")]
    [Arguments("aes-128-gcm")]
    [Arguments("")]
    public async Task StandardVmess_RespectsEncryption(string encryption)
    {
        var node = VmessFmt.ResolveStdVmess($"vmess://test@example.invalid:443?type=tcp&encryption={encryption}");
        await node!.GetProtocolExtra().VmessSecurity.Should().BeEqualTo(encryption == "" ? Global.DefaultSecurity : encryption);
    }
}
