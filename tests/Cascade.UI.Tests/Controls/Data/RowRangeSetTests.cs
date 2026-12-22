#pragma warning disable CA5394 // Random picks test inputs, not secrets

using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Cascade.UI.Tests.Controls.Data;

/// <summary>The set of selected rows, and the texts of the rows drawn lately.</summary>
public class RowRangeSetTests
{
    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task RandomChangesGiveWhatASetOfNumbersGives(int seed)
    {
        var random = new Random(seed);
        var expected = new SortedSet<int>();
        var rows = new RowRangeSet();
        for (int step = 0; step < 4000; step++)
        {
            int row = random.Next(200);
            switch (random.Next(8))
            {
                case 0:
                    int end = row + random.Next(-1, 20);
                    rows.AddRange(row, end);
                    for (int r = row; r < end; r++)
                    {
                        expected.Add(r);
                    }

                    break;
                case 1 or 2:
                    await Assert.That(rows.Add(row)).IsEqualTo(expected.Add(row));
                    break;
                case 3 when random.Next(40) == 0:
                    rows.Clear();
                    expected.Clear();
                    break;
                default:
                    await Assert.That(rows.Remove(row)).IsEqualTo(expected.Remove(row));
                    break;
            }

            bool isSame = rows.Count == expected.Count && rows.SequenceEqual(expected) && rows.Contains(row) == expected.Contains(row);
            for (int i = 1; i < rows.Ranges.Count; i++)
            {
                isSame &= rows.Ranges[i].Start > rows.Ranges[i - 1].End;
            }

            await Assert.That(isSame).IsTrue().Because($"seed {seed}, step {step}");
        }
    }

    [Test]
    public async Task ACopyKeepsOnlyTheRowsThatExistAndIsItsOwn()
    {
        var rows = new RowRangeSet();
        rows.AddRange(2, 5);
        rows.AddRange(8, 12);
        rows.AddRange(20, 30);

        var copy = new RowRangeSet();
        copy.CopyFrom(rows, 10);
        await Assert.That(string.Join(",", copy)).IsEqualTo("2,3,4,8,9");
        await Assert.That(copy.Count).IsEqualTo(5);

        var whole = new RowRangeSet(rows);
        whole.Remove(3);
        await Assert.That(rows.Contains(3)).IsTrue();
        await Assert.That(whole.Count).IsEqualTo(rows.Count - 1);
    }

    [Test]
    public async Task BitsBecomeRanges()
    {
        var random = new Random(7);
        ulong[] bits = new ulong[5];
        var expected = new SortedSet<int>();
        void Set(int row)
        {
            bits[row >> 6] |= 1UL << (row & 63);
            expected.Add(row);
        }

        for (int i = 0; i < 90; i++)
        {
            Set(random.Next(128));
        }

        // A whole word, one that runs into the next, and the very last bit.
        for (int row = 128; row < 200; row++)
        {
            Set(row);
        }

        Set(319);
        var rows = RowRangeSet.FromBits(bits);
        await Assert.That(rows.SequenceEqual(expected)).IsTrue();
        await Assert.That(rows.Count).IsEqualTo(expected.Count);
        await Assert.That(RowRangeSet.FromBits([]).Count).IsEqualTo(0);
        await Assert.That(RowRangeSet.FromBits([ulong.MaxValue, ulong.MaxValue]).Ranges.Count).IsEqualTo(1);
    }

    [Test]
    public async Task TextsAreKeptForTheRowsShownLatelyAndNeverMixedUp()
    {
        var cache = new CellTextCache(rowCount: 500_000, columnCount: 2);
        for (int row = 0; row < 6000; row++)
        {
            cache.Set(row, 499_999 - row, 1, $"text {row}");
        }

        await Assert.That(cache.Get(5999, 494_000, 1)).IsEqualTo("text 5999");
        await Assert.That(cache.Get(5999, 494_000, 0)).IsNull();
        await Assert.That(cache.Get(5999, 17, 1)).IsNull().Because("another row is shown there now");
        await Assert.That(cache.Get(0, 499_999, 1)).IsNull().Because("later rows took its place");

        cache.ClearRow(494_000);
        await Assert.That(cache.Get(5999, 494_000, 1)).IsNull();
        await Assert.That(cache.Get(5998, 494_001, 1)).IsEqualTo("text 5998");
        cache.Clear();
        await Assert.That(cache.Get(5998, 494_001, 1)).IsNull();
        await Assert.That(cache.Fits(500_000, 2) && !cache.Fits(499_999, 2) && !cache.Fits(500_000, 3)).IsTrue();
    }
}
