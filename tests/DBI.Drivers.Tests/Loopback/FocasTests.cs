using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using DBI.Drivers.Core;
using DBI.Drivers.Fanuc;
using Samples.Fanuc;
using static DBI.Drivers.Fanuc.FocasFunction;

namespace DBI.Drivers.Tests.Loopback;

public sealed class FocasTests
{
    static readonly FocasConfiguration Config = new("127.0.0.1", 8193, FocasModel.Series0iF, FocasMachine.Machining);
    static readonly PlcTagRequest Run = new("run", "status.run", PlcDataType.Int16);
    static readonly PlcTagRequest Alarm = new("alarm", "status.alarm", PlcDataType.Int16);
    static readonly PlcTagRequest Spindle = new("s", "actual.spindle", PlcDataType.Int32);
    static readonly PlcTagRequest Feed = new("f", "actual.feed", PlcDataType.Int32);

    sealed class Sdk : IFocasSdk
    {
        public ConcurrentQueue<string> Calls { get; } = new();
        public ConcurrentQueue<int> Threads { get; } = new();
        public short AllocateResult, FreeResult;
        public Func<FocasFunction, short>? OnRead;
        public Action? OnAllocate, OnFree;
        public ushort Handle = 0xFF53;
        public Dictionary<FocasFunction, string> Records = new()
        {
            [SystemInfo] = "020608002030204D41313233303030312033",
            [Status] = "020099000100030002000100010008001800",
            [ActualFeed] = "FFFF111100000080",
            [ActualSpindle] = "5555AAAAFFFFFF7F"
        };

        public short Allocate(string host, ushort port, int timeoutSeconds, out ushort handle)
        {
            Log("allocate");
            if (host != "127.0.0.1" || port != 8193 || timeoutSeconds != 4) throw new ArgumentException();
            OnAllocate?.Invoke();
            handle = Handle;
            return AllocateResult;
        }

        public short Read(ushort handle, FocasFunction function, Span<byte> record)
        {
            Log(function.ToString());
            if (handle != Handle) throw new ArgumentException();
            short status = OnRead?.Invoke(function) ?? 0;
            if (status != 0) return status;
            var bytes = Convert.FromHexString(Records[function]);
            if (record.Length != bytes.Length) throw new ArgumentException();
            bytes.CopyTo(record);
            return 0;
        }

        public short Free(ushort handle)
        {
            Log("free");
            if (handle != Handle) throw new ArgumentException();
            OnFree?.Invoke();
            return FreeResult;
        }

        public void Dispose() => Log("dispose");
        public void Log(string name)
        {
            Threads.Enqueue(Environment.CurrentManagedThreadId);
            Calls.Enqueue(name);
        }
    }

    [Fact]
    public async Task Sample_sdk_owns_one_thread_including_factory_and_dispose()
    {
        SimulatedFocas? sdk = null;
        await using var client = new FocasClient(Config, () => sdk = new());
        Assert.Null(sdk);
        Assert.Equal(DriverCapabilities.Read | DriverCapabilities.BatchRead, client.Capabilities);
        Assert.Equal(PlcErrorKind.Disconnected, (await client.ReadAsync<short>(Run)).Error?.Kind);
        Assert.Null(sdk);
        await Task.WhenAll(client.ConnectAsync(), client.ConnectAsync());
        Assert.Equal(1, client.Generation);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        Assert.Equal(3, (await client.ReadAsync<short>(Run)).GetValueOrThrow());
        Assert.Equal(2470, (await client.ReadAsync<int>(Spindle)).GetValueOrThrow());
        Assert.Equal(1200, (await client.ReadAsync<int>(Feed)).GetValueOrThrow());
        Assert.Equal(4, sdk!.Reads);
        await client.DisposeAsync();
        await client.DisposeAsync();
        Assert.True(sdk.Released);
        Assert.Equal(PlcConnectionState.Disposed, client.State);
        Assert.Equal(PlcErrorKind.Disposed, (await client.ReadAsync<int>(Feed)).Error?.Kind);
        Assert.Null(client.SystemInfo);
    }

    [Theory]
    [InlineData("020408002030204D41313233303030312033", FocasModel.Series0iD, FocasMachine.Machining)]
    [InlineData("020408002030205441313233303030312033", FocasModel.Series0iD, FocasMachine.Turning)]
    [InlineData("020608002030204D41313233303030312033", FocasModel.Series0iF, FocasMachine.Machining)]
    [InlineData("020608002030205441313233303030312033", FocasModel.Series0iF, FocasMachine.Turning)]
    public async Task Controller_identity_and_raw_abi_record_offsets(string identity, FocasModel model, FocasMachine machine)
    {
        var sdk = new Sdk { Handle = 0 };
        sdk.Records[SystemInfo] = identity;
        await using var client = new FocasClient(Config with { Model = model, Machine = machine }, () => sdk);
        await client.ConnectAsync();
        Assert.Equal(new FocasSystemInfo(model, machine, "A123", "0001", 3, 8), client.SystemInfo);
        var status = new[] { "hdck", "aut", "run", "motion", "mstb", "emergency", "alarm", "edit" }
            .Select(n => new PlcTagRequest(n, "status." + n, PlcDataType.Int16)).ToArray();
        var results = (await client.ReadManyAsync([Feed, .. status, Spindle, Run, Feed])).Results;
        Assert.All(results, r =>
        {
            Assert.True(r.IsGood);
            Assert.Equal(TimeSpan.Zero, r.TimestampUtc.Offset);
            Assert.Equal(TimestampSource.Client, r.TimestampSource);
        });
        Assert.Equal(new object[] { int.MinValue, (short)2, (short)1, (short)3, (short)2, (short)1, (short)1,
            (short)8, (short)24, int.MaxValue, (short)3, int.MinValue }, results.Select(r => r.Value));
        Assert.Equal(results[3].TimestampUtc, results[10].TimestampUtc);
        Assert.Equal(new[] { "f", "hdck", "aut", "run", "motion", "mstb", "emergency", "alarm", "edit", "s", "run", "f" },
            results.Select(r => r.Id));
        await client.DisconnectAsync();
        Assert.Equal(["allocate", "SystemInfo", "ActualFeed", "Status", "ActualSpindle", "free", "dispose"], sdk.Calls.ToArray());
        Assert.Single(sdk.Threads.Distinct());
    }

    [Theory]
    [InlineData("020408002030204D41313233303030312033", PlcErrorKind.Unsupported)]
    [InlineData("020608003135204D41313233303030312033", PlcErrorKind.Unsupported)]
    [InlineData("0206080020304D5441313233303030312033", PlcErrorKind.Unsupported)]
    [InlineData("000608002030204D41313233303030312033", PlcErrorKind.Unsupported)]
    [InlineData("020608002030204D41313233303030312039", PlcErrorKind.Frame)]
    [InlineData("020608002030204D41313233303030312000", PlcErrorKind.Frame)]
    [InlineData("020608002030204D4131323330FF30312033", PlcErrorKind.Frame)]
    public async Task Reject_wrong_family_or_damaged_sysinfo_before_status(string identity, PlcErrorKind kind)
    {
        var sdk = new Sdk();
        sdk.Records[SystemInfo] = identity;
        await using var client = new FocasClient(Config, () => sdk);
        var ex = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
        Assert.Equal(kind, ex.Error.Kind);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        await client.Cleanup.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(["allocate", "SystemInfo", "free", "dispose"], sdk.Calls.ToArray());
    }

    [Fact]
    public void Validate_before_sdk_creation()
    {
        foreach (var bad in new[] { Config with { Host = "invalid host" }, Config with { Host = "localhost\0" },
            Config with { Host = "::1" }, Config with { Host = "127.1" }, Config with { Port = -1 },
            Config with { NativeTimeoutSeconds = 0 }, Config with { NativeTimeoutSeconds = 121 },
            Config with { Port = 65536 }, Config with { Model = (FocasModel)99 }, Config with { Machine = (FocasMachine)9 },
            Config with { MaxPending = 0 }, Config with { ReadRetries = 4 } })
            Assert.ThrowsAny<ArgumentException>(() => new FocasClient(bad, () => throw new InvalidOperationException()));
    }

    [Fact]
    public async Task Reject_ambiguous_abi_paths_and_unloadable_library_without_searching_PATH()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture is not (Architecture.X86 or Architecture.X64))
        {
            Assert.Throws<PlatformNotSupportedException>(() => FocasClient.FromInstalledSdk(Config, "Fwlib32.dll"));
            return;
        }
        string matching = Environment.Is64BitProcess ? "Fwlib64.dll" : "Fwlib32.dll";
        string other = Environment.Is64BitProcess ? "Fwlib32.dll" : "Fwlib64.dll";
        string folder = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
        Assert.Throws<ArgumentException>(() => FocasClient.FromInstalledSdk(Config, matching));
        Assert.Throws<ArgumentException>(() => FocasClient.FromInstalledSdk(Config, Path.Combine(folder, other)));
        Assert.Throws<ArgumentException>(() => FocasClient.FromInstalledSdk(Config, Path.Combine(folder, "other.dll")));
        await using var client = FocasClient.FromInstalledSdk(Config, Path.Combine(folder, matching));
        var ex = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
        Assert.Equal(PlcErrorKind.Configuration, ex.Error.Kind);
        Assert.DoesNotContain(folder, ex.Message);
        Assert.Null(await client.Cleanup);
    }

    [Fact]
    public async Task Invalid_fields_and_every_write_fail_before_native_io()
    {
        var sdk = new Sdk();
        await using var client = new FocasClient(Config, () => sdk);
        await client.ConnectAsync();
        var invalid = new[] { Run with { Id = " " }, Run with { Address = "status.RUN" }, Run with { Address = "status.tmmode" },
            Run with { Count = 2 }, Run with { WordOrder = WordOrder.LowFirst }, Run with { ByteOrder = ByteOrder.BigEndian },
            Run with { Text = new(PlcEncoding.Ascii) }, Run with { DataType = PlcDataType.Int32 },
            Feed with { DataType = PlcDataType.UInt32 } };
        var results = await client.ReadManyAsync(invalid);
        Assert.All(results.Results, r => { Assert.Equal(PlcQuality.Bad, r.Quality); Assert.Null(r.Value); });
        Assert.Equal(PlcErrorKind.Conversion, (await client.ReadAsync<int>(Run)).Error?.Kind);
        var write = await client.WriteAsync(Run, (short)1);
        Assert.Equal(PlcWriteOutcome.NotSent, write.Outcome);
        Assert.Equal(PlcErrorKind.Unsupported, write.Error?.Kind);
        await Assert.ThrowsAsync<PlcException>(() => client.ReadManyAsync(Enumerable.Repeat(Run, 1025).ToArray()));
        Assert.Empty((await client.ReadManyAsync([])).Results);
        Assert.Equal(["allocate", "SystemInfo"], sdk.Calls.ToArray());
    }

    [Theory]
    [InlineData(-17, PlcErrorKind.Frame)]
    [InlineData(-16, PlcErrorKind.Transport)]
    [InlineData(-15, PlcErrorKind.Configuration)]
    [InlineData(-8, PlcErrorKind.Transport)]
    [InlineData(-7, PlcErrorKind.Configuration)]
    public async Task Allocation_failure_never_frees_unowned_handle(short code, PlcErrorKind kind)
    {
        var sdk = new Sdk { AllocateResult = code };
        await using var client = new FocasClient(Config, () => sdk);
        var ex = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
        Assert.Equal(kind, ex.Error.Kind);
        var error = Assert.IsType<FocasError>(ex.Error);
        Assert.Equal(code, error.Status);
        Assert.Equal("cnc_allclibhndl3", error.Function);
        Assert.Null(await client.Cleanup);
        Assert.Equal(["allocate", "dispose"], sdk.Calls.ToArray());
    }

    [Fact]
    public async Task Function_error_is_local_to_its_group_and_retains_status()
    {
        var sdk = new Sdk { OnRead = f => f == Status ? (short)6 : (short)0 };
        await using var client = new FocasClient(Config with { ReadRetries = 3 }, () => sdk);
        await client.ConnectAsync();
        var results = (await client.ReadManyAsync([Run, Run with { Address = "x" }, Spindle, Alarm])).Results;
        Assert.True(results[2].IsGood);
        Assert.Equal(PlcErrorKind.Address, results[1].Error?.Kind);
        Assert.Equal(PlcErrorKind.Device, results[0].Error?.Kind);
        Assert.Same(results[0].Error, results[3].Error);
        var error = Assert.IsType<FocasError>(results[3].Error);
        Assert.Equal("cnc_statinfo", error.Function);
        Assert.Equal(6u, error.NativeCode);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        Assert.Equal(["allocate", "SystemInfo", "Status", "ActualSpindle"], sdk.Calls.ToArray());
    }

    [Theory]
    [InlineData(-8)]
    [InlineData(-16)]
    public async Task Network_failure_releases_before_reacquire_and_reads_only_failed_group_twice(short failure)
    {
        var first = new Sdk { OnRead = f => f == Status ? failure : (short)0 };
        var second = new Sdk { Handle = 3 };
        int count = 0;
        await using var client = new FocasClient(Config with { ReadRetries = 1, RetryDelay = TimeSpan.FromMilliseconds(5) },
            () => ++count == 1 ? first : first.Calls.Last() == "dispose" ? second : throw new InvalidOperationException());
        await client.ConnectAsync();
        Assert.True((await client.ReadManyAsync([Spindle, Run, Feed])).IsGood);
        Assert.Equal(2, client.Generation);
        Assert.Equal(["allocate", "SystemInfo", "ActualSpindle", "Status", "free", "dispose"], first.Calls.ToArray());
        Assert.Equal(["allocate", "SystemInfo", "Status", "ActualFeed"], second.Calls.ToArray());
    }

    [Fact]
    public async Task Busy_retries_are_bounded_without_new_handle_or_crossing_batch_deadline()
    {
        var sdk = new Sdk { OnRead = f => f == Status ? (short)-1 : (short)0 };
        await using var client = new FocasClient(Config with { ReadRetries = 2, RetryDelay = TimeSpan.FromMilliseconds(5) }, () => sdk);
        await client.ConnectAsync();
        var result = await client.ReadAsync<short>(Run);
        var error = Assert.IsType<FocasError>(result.Error);
        Assert.Equal(-1, error.Status);
        Assert.Equal(65535u, error.NativeCode);
        Assert.Equal(PlcConnectionState.Communicating, client.State);
        Assert.Equal(3, sdk.Calls.Count(c => c == "Status"));
    }

    [Fact]
    public async Task Fatal_error_does_not_read_later_groups_and_manual_reconnect_revalidates_model()
    {
        var sdk = new Sdk { OnRead = f => f == Status ? (short)-17 : (short)0 };
        var next = new Sdk();
        next.Records[SystemInfo] = "020408002030204D41313233303030312033";
        int count = 0;
        await using var client = new FocasClient(Config, () => ++count == 1 ? sdk : next);
        await client.ConnectAsync();
        var results = (await client.ReadManyAsync([Feed, Run, Spindle])).Results;
        Assert.True(results[0].IsGood);
        Assert.Equal(PlcErrorKind.Frame, results[1].Error?.Kind);
        Assert.Same(results[1].Error, results[2].Error);
        Assert.Equal(PlcConnectionState.Disconnected, client.State);
        var ex = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
        Assert.Equal(PlcErrorKind.Unsupported, ex.Error.Kind);
        Assert.DoesNotContain("ActualSpindle", sdk.Calls);
        Assert.Equal(1, client.Generation);
    }

    [Fact]
    public async Task Queued_cancellation_and_pre_cancel_do_not_teardown_the_active_handle()
    {
        using var block = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sdk = new Sdk
        {
            OnRead = f =>
            {
                if (f == Status) { entered.TrySetResult(); block.Wait(TimeSpan.FromSeconds(5)); }
                return 0;
            }
        };
        await using var client = new FocasClient(Config, () => sdk);
        using var cts = new CancellationTokenSource();
        await client.ConnectAsync();
        var first = client.ReadAsync<short>(Run);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var next = client.ReadAsync<int>(Feed, cts.Token);
            await cts.CancelAsync();
            Assert.Equal(PlcErrorKind.Cancelled, (await next).Error?.Kind);
            Assert.Equal(PlcErrorKind.Cancelled, (await client.ReadAsync<int>(Spindle, cts.Token)).Error?.Kind);
            Assert.Equal(PlcConnectionState.Communicating, client.State);
            Assert.Equal("Status", sdk.Calls.Last());
        }
        finally { block.Set(); }
        Assert.True((await first).IsGood);
        Assert.True((await client.ReadAsync<int>(Feed)).IsGood);
        Assert.Equal(["allocate", "SystemInfo", "Status", "ActualFeed"], sdk.Calls.ToArray());
    }

    [Fact]
    public async Task One_session_serializes_concurrent_callers_and_limits_waiters()
    {
        using var block = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sdk = new Sdk
        {
            OnRead = f =>
            {
                if (f == Status) { entered.TrySetResult(); block.Wait(TimeSpan.FromSeconds(5)); }
                return 0;
            }
        };
        await using var client = new FocasClient(Config with { MaxPending = 2 }, () => sdk);
        await client.ConnectAsync();
        var first = client.ReadAsync<short>(Run);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        var next = client.ReadAsync<int>(Feed);
        try
        {
            Assert.Equal(PlcErrorKind.Capacity, (await client.ReadAsync<int>(Spindle)).Error?.Kind);
            Assert.Equal("Status", sdk.Calls.Last());
        }
        finally { block.Set(); }
        Assert.True((await first).IsGood);
        Assert.True((await next).IsGood);
        Assert.Equal("ActualFeed", sdk.Calls.Last());
        await client.DisconnectAsync();
        Assert.Single(sdk.Threads.Distinct());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Abandoned_allocation_frees_late_handle_without_reading_identity(bool cancel)
    {
        using var block = new ManualResetEventSlim();
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sdk = new Sdk { OnAllocate = () => { started.SetResult(); block.Wait(TimeSpan.FromSeconds(5)); } };
        await using var client = new FocasClient(Config with
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(cancel ? 4000 : 350)
        }, () => sdk);
        var opening = client.ConnectAsync(cts.Token);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            if (cancel) await cts.CancelAsync();
            var ex = await Assert.ThrowsAsync<PlcException>(() => opening.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(cancel ? PlcErrorKind.Cancelled : PlcErrorKind.Timeout, ex.Error.Kind);
            Assert.Equal(PlcConnectionState.Disconnected, client.State);
            Assert.False(client.Cleanup.IsCompleted);
        }
        finally { block.Set(); }
        Assert.Null(await client.Cleanup.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(["allocate", "free", "dispose"], sdk.Calls.ToArray());
        Assert.Single(sdk.Threads.Distinct());
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("timeout")]
    [InlineData("dispose")]
    [InlineData("disconnect")]
    public async Task Blocking_native_call_is_quarantined_until_same_thread_cleanup(string action)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var block = new ManualResetEventSlim();
        using var cts = new CancellationTokenSource();
        var sdk = new Sdk
        {
            OnRead = f =>
            {
                if (f == Status) { entered.SetResult(); block.Wait(TimeSpan.FromSeconds(6)); }
                return 0;
            }
        };
        int count = 0;
        var next = new Sdk();
        await using var client = new FocasClient(Config with
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(400), TransactionTimeout = TimeSpan.FromMilliseconds(450)
        }, () => ++count == 1 ? sdk : next);
        await client.ConnectAsync();
        var work = client.ReadManyAsync([Feed, Run, Spindle], cts.Token);
        Task close = Task.CompletedTask;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            if (action == "cancel") await cts.CancelAsync();
            if (action == "disconnect") close = client.DisconnectAsync();
            if (action == "dispose") close = client.DisposeAsync().AsTask();
            var results = (await work.WaitAsync(TimeSpan.FromSeconds(2))).Results;
            Assert.True(results[0].IsGood);
            Assert.Equal(action == "timeout" ? PlcErrorKind.Timeout : PlcErrorKind.Cancelled, results[1].Error?.Kind);
            Assert.False(results[2].IsGood);
            Assert.False(client.Cleanup.IsCompleted);
            Assert.DoesNotContain("free", sdk.Calls);
            if (action is "cancel" or "timeout")
            {
                var ex = await Assert.ThrowsAsync<PlcException>(() => client.ConnectAsync());
                Assert.Equal(PlcErrorKind.Timeout, ex.Error.Kind);
                Assert.Equal(1, count);
            }
        }
        finally { block.Set(); }
        await close;
        Assert.Null(await client.Cleanup.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(["allocate", "SystemInfo", "ActualFeed", "Status", "free", "dispose"], sdk.Calls.ToArray());
        Assert.Single(sdk.Threads.Distinct());
        if (action != "dispose")
        {
            await client.ConnectAsync();
            Assert.Equal(2, count);
            Assert.Equal(3, (await client.ReadAsync<short>(Run)).GetValueOrThrow());
        }
    }

    [Fact]
    public async Task Failed_free_is_visible_never_retried_and_sdk_always_disposed()
    {
        var sdk = new Sdk { FreeResult = -8 };
        await using var client = new FocasClient(Config, () => sdk);
        await client.ConnectAsync();
        var failure = await Assert.ThrowsAsync<PlcException>(() => client.DisconnectAsync());
        Assert.Equal(-8, Assert.IsType<FocasError>(failure.Error).Status);
        Assert.Same(failure.Error, client.LastCleanupError);
        await client.DisconnectAsync();
        Assert.Equal(["allocate", "SystemInfo", "free", "dispose"], sdk.Calls.ToArray());
    }

    [Fact]
    public async Task Hung_free_reports_timeout_and_exposes_eventual_cleanup()
    {
        using var block = new ManualResetEventSlim();
        var sdk = new Sdk { OnFree = () => block.Wait(TimeSpan.FromSeconds(6)) };
        var config = Config with { TransactionTimeout = TimeSpan.FromMilliseconds(250) };
        await using var client = new FocasClient(config, () => sdk);
        await client.ConnectAsync();
        try
        {
            var ex = await Assert.ThrowsAsync<PlcException>(() => client.DisposeAsync().AsTask());
            Assert.Equal(PlcErrorKind.Timeout, ex.Error.Kind);
            Assert.Equal(PlcConnectionState.Disposed, client.State);
            Assert.False(client.Cleanup.IsCompleted);
        }
        finally { block.Set(); }
        Assert.Null(await client.Cleanup.WaitAsync(TimeSpan.FromSeconds(3)));
        await client.DisposeAsync();
        Assert.Equal(["allocate", "SystemInfo", "free", "dispose"], sdk.Calls.ToArray());
    }
}
