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
    public void AVersionTwoFileReadsWithHiddenFalseEverywhereAndNoMigration()
    {
        // The version the owner's real store is on today, so it is the one upgrade that actually happens
        // to a file in use. Version 2 has publishedKey and no hidden, which is the whole difference.
        var store = Read("""
            { "version": 2, "films": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "records": [ { "tmdbId": 78, "publishedKey": "78-117" } ] } ] }
            """);

        Assert.Equal(RecordStore.CurrentVersion, store.Version);

        var record = Assert.Single(Assert.Single(store.Films).Records);
        Assert.False(record.Hidden);
        Assert.Equal("78-117", record.PublishedKey);   // and the member version 2 DID have is still read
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
    public void AFileFromTheNextVersionIsStillRefusedAndTheMessageNamesTheReadableRange()
    {
        var ex = Assert.Throws<RecordStoreException>(() => Read("""
            { "version": 7, "films": [] }
            """));

        Assert.Contains("versions 1 to 6", ex.Message, StringComparison.Ordinal);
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
    public void ASeriesEntryMayNotSetAppleGenreEither()
    {
        // TvPipeline.Apply reads Titles and Extra and nothing else, so a series' appleGenre was accepted and
        // silently dropped - which is what SeriesEntry's own doc comment says the reader refuses to do.
        var ex = Assert.Throws<RecordStoreException>(() => Read("""
            { "version": 3, "series": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "record": { "tmdbId": 9000007, "appleGenre": "Drama" } } ] }
            """));

        Assert.Contains("appleGenre", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEntryThatOnlyHidesIsNotAnEntryThatOverridesNothing()
    {
        // RequireUsableRecord refuses a record that SaysNothing (an empty override, with a
        // trimmed-empty franchise set aside first). Hiding IS a correction, so the
        // record a hide-only entry holds must not compare equal to the empty one.
        Assert.NotEqual(new RecordOverride(), new RecordOverride(Hidden: true));

        var store = Read("""
            { "version": 3, "films": [ { "identityKey": "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678",
              "records": [ { "hidden": true } ] } ] }
            """);

        Assert.True(Assert.Single(Assert.Single(store.Films).Records).Hidden);
    }

    [Fact]
    public void AnExplicitHiddenFalseIsReadRatherThanRefused()
    {
        // The flag is skipped when WRITING a default, so no file this project saves carries "hidden": false
        // -- and the owner hand-edits record-store.json, so one he typed himself must still be read rather
        // than refused. The reader uses UnmappedMemberHandling.Disallow, which throws on any member it does
        // not know, so what this pins is that "hidden" is KNOWN whatever the writer chooses to emit: rename
        // the JSON property and this line stops parsing at all.
        // MEASURED, because the obvious reading of it is wrong: JsonIgnoreCondition.Always does NOT make
        // Disallow throw here -- the member stays mapped and the value is silently discarded, which fails
        // four tests that read a true (three here and the example-store test in RepositoryFileTests) and
        // leaves this one green. The ignore condition's blast radius is reading and writing VALUES, not
        // whether the name is accepted. Renaming the JSON property is the mutation this test fails under.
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
        var ex = Assert.Throws<RecordStoreException>(
            () => Read($"{{ \"version\": {RecordStore.CurrentVersion}, \"films\": 7 }}"));

        Assert.Contains("\"hidden\"", ex.Message, StringComparison.Ordinal);

        // The CONSTANT and not a literal 3, which is what the name promises: a literal here would come
        // loose at the next version bump and fail for a reason that has nothing to do with the message.
        Assert.Contains($"\"version\": {RecordStore.CurrentVersion}", ex.Message, StringComparison.Ordinal);
    }
}
