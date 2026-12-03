using System;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using OmniAssert;
using Xunit;
using Assert = Xunit.Assert;

namespace meerkat.Tests;

[Xunit.Collection("MeerkatUnitTests")]
public class MeerkatSoftDeleteTests
{
    private class NonSoftDeleteEntity : Schema<Guid>
    {
        public string Name { get; set; } = string.Empty;
    }

    [meerkat.Attributes.Collection(SoftDelete = true, TrackTimestamps = false)]
    private class SoftDeleteUntrackedEntity : Schema<Guid>
    {
        public string Name { get; set; } = string.Empty;
    }

    [meerkat.Attributes.Collection(SoftDelete = true, TrackTimestamps = true)]
    private class SoftDeleteTrackedEntity : Schema<Guid>
    {
        public string Name { get; set; } = string.Empty;
    }

    [Fact]
    public void ApplySoftDeleteFilter_ShouldReturnOriginalFilter_WhenSoftDeleteDisabled()
    {
        var filter = Builders<NonSoftDeleteEntity>.Filter.Eq(x => x.Name, "test");
        var result = Meerkat.ApplySoftDeleteFilter<NonSoftDeleteEntity, Guid>(filter);
        result.Must().Be(filter);
    }

    [Fact]
    public void ApplySoftDeleteFilter_ShouldReturnEmpty_WhenSoftDeleteDisabledAndFilterIsNull()
    {
        var result = Meerkat.ApplySoftDeleteFilter<NonSoftDeleteEntity, Guid>(null!);
        result.Must().Be(FilterDefinition<NonSoftDeleteEntity>.Empty);
    }

    [Fact]
    public void ApplySoftDeleteFilter_ShouldReturnOriginalFilter_WhenIncludeDeletedIsTrue()
    {
        var filter = Builders<SoftDeleteUntrackedEntity>.Filter.Eq(x => x.Name, "test");
        var result = Meerkat.ApplySoftDeleteFilter<SoftDeleteUntrackedEntity, Guid>(filter, includeDeleted: true);
        result.Must().Be(filter);
    }

    [Fact]
    public void ApplySoftDeleteFilter_ShouldReturnNotDeletedFilter_WhenFilterIsNull()
    {
        var result = Meerkat.ApplySoftDeleteFilter<SoftDeleteUntrackedEntity, Guid>(null!, includeDeleted: false);
        var serializerRegistry = BsonSerializer.SerializerRegistry;
        var serializer = serializerRegistry.GetSerializer<SoftDeleteUntrackedEntity>();
        var rendered = result.Render(new RenderArgs<SoftDeleteUntrackedEntity>(serializer, serializerRegistry));

        rendered.Contains("DeletedAt").Must().BeTrue();
        rendered["DeletedAt"].BsonType.Must().Be(BsonType.Null);
    }

    [Fact]
    public void ApplySoftDeleteFilter_ShouldCombineWithNotDeletedFilter_WhenFilterIsNotNull()
    {
        var filter = Builders<SoftDeleteUntrackedEntity>.Filter.Eq(x => x.Name, "test");
        var result = Meerkat.ApplySoftDeleteFilter<SoftDeleteUntrackedEntity, Guid>(filter, includeDeleted: false);
        var serializerRegistry = BsonSerializer.SerializerRegistry;
        var serializer = serializerRegistry.GetSerializer<SoftDeleteUntrackedEntity>();
        var rendered = result.Render(new RenderArgs<SoftDeleteUntrackedEntity>(serializer, serializerRegistry));

        rendered.Contains("Name").Must().BeTrue();
        rendered["Name"].AsString.Must().Be("test");
        rendered.Contains("DeletedAt").Must().BeTrue();
        rendered["DeletedAt"].BsonType.Must().Be(BsonType.Null);
    }

    [Fact]
    public void BuildSoftDeleteUpdate_ShouldIncludeOnlyDeletedAt_WhenNotTracked()
    {
        var update = Meerkat.BuildSoftDeleteUpdate<SoftDeleteUntrackedEntity, Guid>();
        var serializerRegistry = BsonSerializer.SerializerRegistry;
        var serializer = serializerRegistry.GetSerializer<SoftDeleteUntrackedEntity>();
        var rendered = update.Render(new RenderArgs<SoftDeleteUntrackedEntity>(serializer, serializerRegistry)).AsBsonDocument;

        rendered.Contains("$set").Must().BeTrue();
        var setDoc = rendered["$set"].AsBsonDocument;
        setDoc.Contains("DeletedAt").Must().BeTrue();
        setDoc.Contains("UpdatedAt").Must().BeFalse();
    }

    [Fact]
    public void BuildSoftDeleteUpdate_ShouldIncludeDeletedAtAndUpdatedAt_WhenTracked()
    {
        var update = Meerkat.BuildSoftDeleteUpdate<SoftDeleteTrackedEntity, Guid>();
        var serializerRegistry = BsonSerializer.SerializerRegistry;
        var serializer = serializerRegistry.GetSerializer<SoftDeleteTrackedEntity>();
        var rendered = update.Render(new RenderArgs<SoftDeleteTrackedEntity>(serializer, serializerRegistry)).AsBsonDocument;

        rendered.Contains("$set").Must().BeTrue();
        var setDoc = rendered["$set"].AsBsonDocument;
        setDoc.Contains("DeletedAt").Must().BeTrue();
        setDoc.Contains("UpdatedAt").Must().BeTrue();
    }

    [Fact]
    public void BuildRestoreUpdate_ShouldUnsetDeletedAt_WhenNotTracked()
    {
        var update = Meerkat.BuildRestoreUpdate<SoftDeleteUntrackedEntity, Guid>();
        var serializerRegistry = BsonSerializer.SerializerRegistry;
        var serializer = serializerRegistry.GetSerializer<SoftDeleteUntrackedEntity>();
        var rendered = update.Render(new RenderArgs<SoftDeleteUntrackedEntity>(serializer, serializerRegistry)).AsBsonDocument;

        rendered.Contains("$unset").Must().BeTrue();
        var unsetDoc = rendered["$unset"].AsBsonDocument;
        unsetDoc.Contains("DeletedAt").Must().BeTrue();
        rendered.Contains("$set").Must().BeFalse();
    }

    [Fact]
    public void BuildRestoreUpdate_ShouldUnsetDeletedAtAndSetUpdatedAt_WhenTracked()
    {
        var update = Meerkat.BuildRestoreUpdate<SoftDeleteTrackedEntity, Guid>();
        var serializerRegistry = BsonSerializer.SerializerRegistry;
        var serializer = serializerRegistry.GetSerializer<SoftDeleteTrackedEntity>();
        var rendered = update.Render(new RenderArgs<SoftDeleteTrackedEntity>(serializer, serializerRegistry)).AsBsonDocument;

        rendered.Contains("$unset").Must().BeTrue();
        var unsetDoc = rendered["$unset"].AsBsonDocument;
        unsetDoc.Contains("DeletedAt").Must().BeTrue();
        rendered.Contains("$set").Must().BeTrue();
        var setDoc = rendered["$set"].AsBsonDocument;
        setDoc.Contains("UpdatedAt").Must().BeTrue();
    }

    private class LegacyEntity : Schema<string>
    {
        public new DateTime? DeletedAt { get; set; }
    }

    [Attributes.Collection(SoftDelete = true)]
    private class AdoptedEntity : LegacyEntity;

    [Attributes.Collection(SoftDelete = true)]
    private class ManagedEntity : Schema<string>;

    [Attributes.Collection(SoftDelete = true)]
    private class IncompatibleEntity : Schema<string>
    {
        public new string? DeletedAt { get; set; }
    }

    [Fact]
    public void LegacyDeletedAt_RoundTripsWithoutEnablingSoftDelete()
    {
        var timestamp = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var document = new BsonDocument { { "_id", "legacy" }, { "DeletedAt", timestamp } };

        var model = BsonSerializer.Deserialize<LegacyEntity>(document);

        Assert.Equal(timestamp, model.DeletedAt);
        Assert.False(model.IsDeleted);
        Assert.Equal(document["DeletedAt"], model.ToBsonDocument()["DeletedAt"]);
    }

    [Fact]
    public void SoftDelete_AdoptsExistingBsonDateMapping()
    {
        var timestamp = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var model = BsonSerializer.Deserialize<AdoptedEntity>(
            new BsonDocument { { "_id", "legacy" }, { "DeletedAt", timestamp } });

        Assert.True(model.IsDeleted);
        Assert.Equal(timestamp, model.DeletedAt);
        Assert.Equal(BsonType.DateTime, model.ToBsonDocument()["DeletedAt"].BsonType);

        model.MarkRestored();
        Assert.Null(model.DeletedAt);
        Assert.False(model.IsDeleted);
    }

    [Fact]
    public void SoftDelete_RejectsAnIncompatibleExistingMapping()
    {
        var error = Assert.Throws<BsonSerializationException>(() => BsonSerializer.LookupSerializer<IncompatibleEntity>());
        Assert.Contains("writable nullable timestamp", error.Message);
    }

    [Fact]
    public void SoftDelete_RoundTripsTheExistingBsonDateFormat()
    {
        var model = new ManagedEntity { Id = "managed" };
        Assert.False(model.ToBsonDocument().Contains("DeletedAt"));

        model.MarkDeleted();
        var document = model.ToBsonDocument();
        var restored = BsonSerializer.Deserialize<ManagedEntity>(document);

        Assert.Equal(BsonType.DateTime, document["DeletedAt"].BsonType);
        Assert.True(restored.IsDeleted);
        Assert.Equal(model.DeletedAt!.Value.ToUnixTimeMilliseconds(),
            restored.DeletedAt!.Value.ToUnixTimeMilliseconds());
    }
}
