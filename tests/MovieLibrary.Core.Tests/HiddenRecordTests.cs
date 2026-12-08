using MovieLibrary.Core.Store;

namespace MovieLibrary.Core.Tests;

public class HiddenRecordTests
{
    private static RecordStore Read(string json) => RecordStoreReader.Read(json, "test.json");

    [Fact]
    public void AVersionOneFileReadsWithHiddenFalseEverywhereAndNoMigration()
    {
        // version 1 predates publishedKey AND hidden; both default, which is the whole upgrade.
        var store = Read("""
            { "version": 1, "films": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "records": [ { "tmdbId": 78 } ] } ] }
            """);

        Assert.Equal(RecordStore.CurrentVersion, store.Version);
        Assert.False(Assert.Single(Assert.Single(store.Films).Records).Hidden);
    }

    [Fact]
    public void AVersionThreeFileRoundTripsHiddenOnOneRecordOfSeveral()
    {
        var store = Read("""
            { "version": 3, "films": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "records": [ { "tmdbId": 78, "runtime": 117, "hidden": true },
                           { "tmdbId": 78, "runtime": 118 } ] } ] }
            """);

        var records = Assert.Single(store.Films).Records;
        Assert.True(records[0].Hidden);
        Assert.False(records[1].Hidden);

        // The writer round-trips what it is given, so this is the file the editor would save. The writer
        // indents (`"hidden": true`), so the brief's compact `"hidden":true` would never match.
        var written = RecordStoreReader.Write(store);
        Assert.Contains("\"hidden\": true", written, StringComparison.Ordinal);

        // Hidden is written only where it is true, so the file stays as sparse as the store is meant to be.
        Assert.Equal(1, written.Split("\"hidden\"").Length - 1);
    }

    [Fact]
    public void AFileFromTheNextVersionIsStillRefusedAndTheMessageNamesThree()
    {
        var ex = Assert.Throws<RecordStoreException>(() => Read("""
            { "version": 4, "films": [] }
            """));

        Assert.Contains("versions 1 to 3", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASeriesEntryMayBeHiddenAndStillRejectsAFilmOnlyField()
    {
        var hidden = Read("""
            { "version": 3, "series": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "record": { "hidden": true } } ] }
            """);

        Assert.True(Assert.Single(hidden.Series).Record.Hidden);

        // The exemption is NARROW, which is only provable by a sibling that is still refused.
        var ex = Assert.Throws<RecordStoreException>(() => Read("""
            { "version": 3, "series": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "record": { "hidden": true, "runtime": 42 } } ] }
            """));

        Assert.Contains("runtime", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEntryThatOnlyHidesIsNotAnEntryThatOverridesNothing()
    {
        // RequireUsableRecord refuses `record == new RecordOverride()`. Hiding IS a correction, so the
        // record a hide-only entry holds must not compare equal to the empty one.
        Assert.NotEqual(new RecordOverride(), new RecordOverride(Hidden: true));

        var store = Read("""
            { "version": 3, "films": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "records": [ { "hidden": true } ] } ] }
            """);

        Assert.True(Assert.Single(Assert.Single(store.Films).Records).Hidden);
    }

    [Fact]
    public void AnExplicitHiddenFalseIsREADRatherThanRefused()
    {
        // The flag is skipped when WRITING a default, so no file this project saves carries "hidden": false
        // -- and the owner hand-edits record-store.json, so one he typed himself must still be read rather
        // than refused. The reader uses UnmappedMemberHandling.Disallow, which throws on any member it does
        // not know, so what this pins is that "hidden" is KNOWN whatever the writer chooses to emit: rename
        // the JSON property and this line stops parsing at all.
        // MEASURED, because the obvious reading of it is wrong: JsonIgnoreCondition.Always does NOT make
        // Disallow throw here -- the member stays mapped and the value is silently discarded, which fails
        // the three tests that read a true and leaves this one green. The ignore condition's blast radius
        // is writing and reading VALUES, not whether the name is accepted.
        var store = Read("""
            { "version": 3, "films": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "records": [ { "tmdbId": 78, "hidden": false } ] } ] }
            """);

        Assert.False(Assert.Single(Assert.Single(store.Films).Records).Hidden);
    }

    [Fact]
    public void TheShapeMessageNamesHiddenAndTheCurrentVersion()
    {
        // The message is the only written-down copy of the file's shape a hand-editor meets. It used to
        // hard-code "version": 2 while the range beside it was interpolated, so the two could disagree.
        var ex = Assert.Throws<RecordStoreException>(() => Read("{ \"version\": 3, \"films\": 7 }"));

        Assert.Contains("\"hidden\"", ex.Message, StringComparison.Ordinal);
        Assert.Contains("\"version\": 3", ex.Message, StringComparison.Ordinal);
    }
}
