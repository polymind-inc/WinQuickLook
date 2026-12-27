using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using WinQuickLook.Preview;

using Xunit;

namespace WinQuickLook.Tests;

public sealed class DirectoryListingTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(DirectoryListing.MaxNames)]
    [InlineData(DirectoryListing.MaxNames + 1)]
    [InlineData(DirectoryListing.MaxItems)]
    [InlineData(DirectoryListing.MaxItems + 50)]
    public async Task BoundsNamesAndCountInOnePass(int total)
    {
        var visited = 0;
        var entries = Enumerable.Range(0, total).Select(i =>
        {
            visited++;
            return ($"{i}.txt", (long)i);
        });

        var listing = await DirectoryListing.ReadAsync(entries, TestContext.Current.CancellationToken);
        var expected = Math.Min(total, DirectoryListing.MaxItems + 1);
        Assert.Equal(expected, await listing.Count);
        Assert.Equal(expected, visited);
        Assert.Equal(Enumerable.Range(0, Math.Min(total, DirectoryListing.MaxNames)).Select(i => $"{i}.txt"), listing.Items.Select(item => item.Name));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(DirectoryListing.MaxNames + 1)]
    public async Task DeniedEnumerationKeepsAnyNamesWithoutReportingAnExactCount(int readable)
    {
        IEnumerable<(string, long)> Entries()
        {
            for (var i = 0; i < readable; i++)
            {
                yield return ($"{i}.txt", 0);
            }

            throw new UnauthorizedAccessException();
        }

        var listing = await DirectoryListing.ReadAsync(Entries(), TestContext.Current.CancellationToken);
        Assert.Null(await listing.Count);
        Assert.Equal(Math.Min(readable, DirectoryListing.MaxNames), listing.Items.Length);
    }

    [Fact]
    public async Task DismissalDoesNotWaitForBlockedEnumeration()
    {
        var token = TestContext.Current.CancellationToken;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        IEnumerable<(string, long)> Entries()
        {
            try
            {
                started.SetResult();
                resume.Task.Wait(TimeSpan.FromSeconds(10), token);
                yield return ("late.txt", 0);
            }
            finally
            {
                released.SetResult();
            }
        }

        var pending = DirectoryListing.ReadAsync(Entries(), lifetime.Token);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            lifetime.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2), token));
            Assert.False(released.Task.IsCompleted);
        }
        finally
        {
            resume.TrySetResult();
        }

        await released.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
    }

    [Fact]
    public void SortsTheWholeFolderBeforeTakingTheFirstNames()
    {
        // NTFS returns "10" before "2" and mixes files with folders.
        var entries = Enumerable.Range(1, 100).Select(i => ($"Photo-{i}.jpg", (long)i))
            .OrderBy(entry => entry.Item1, StringComparer.Ordinal).Append(("zoo/", 0)).Append(("Album 10/", 0)).Append(("album 9/", 0));

        var items = ListingItem.FromFolder(entries, DirectoryListing.MaxNames);
        Assert.Equal(DirectoryListing.MaxNames, items.Length);
        Assert.Equal((string[])["album 9", "Album 10", "zoo"], items.Where(item => item.IsFolder).Select(item => item.Name));
        Assert.Equal(Enumerable.Range(1, 61).Select(i => new ListingItem($"Photo-{i}.jpg", $"Photo-{i}.jpg", false, i)), items[3..]);
    }

    [Fact]
    public async Task MissingFolderIsNotEmpty()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        var listing = await DirectoryListing.ReadAsync(path, TestContext.Current.CancellationToken);
        Assert.Null(await listing.Count);
        Assert.Empty(listing.Items);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ShowsNamesWhileTheCountIsBlockedAndStopsAfterCancellation(bool cancel)
    {
        var token = TestContext.Current.CancellationToken;
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        IEnumerable<(string, long)> Entries()
        {
            for (var i = 0; i < DirectoryListing.MaxNames; i++)
            {
                yield return ($"{DirectoryListing.MaxNames - i}", 0);
            }

            // Simulate a synchronous MoveNext on a slow share.
            resume.Task.Wait(TimeSpan.FromSeconds(10), token);
            yield return ("0", 0);
        }

        DirectoryListing listing;
        try
        {
            listing = await DirectoryListing.ReadAsync(Entries(), lifetime.Token).WaitAsync(TimeSpan.FromSeconds(5), token);
            Assert.Equal(DirectoryListing.MaxNames, listing.Items.Length);
            Assert.False(listing.Count.IsCompleted);
            // Only the names read so far can be sorted.
            Assert.Equal(Enumerable.Range(1, DirectoryListing.MaxNames).Select(i => $"{i}"), listing.Items.Select(item => item.Name));
            if (cancel)
            {
                lifetime.Cancel();
            }
        }
        finally
        {
            resume.TrySetResult();
        }

        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listing.Count);
        }
        else
        {
            Assert.Equal(DirectoryListing.MaxNames + 1, await listing.Count);
        }
    }
}
