using System;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Attributes;
using meerkat.Serialization;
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
    [BsonKnownTypes(typeof(DerivedManagedEntity))]
    private class ManagedEntity : Schema<string>;

    private sealed class DerivedManagedEntity : ManagedEntity;

    [Attributes.Collection(SoftDelete = true)]
    private class OffsetEntity : Schema<string>
    {
        [BsonSerializer(typeof(UtcNullableDateTimeOffsetSerializer))]
        public new DateTimeOffset? DeletedAt { get; set; }
    }

    [Attributes.Collection(SoftDelete = true)]
    private class NonSchemaEntity;

    [Attributes.Collection(SoftDelete = true)]
    private class GenericEntity<T> : Schema<string>;

    [Attributes.Collection(SoftDelete = true)]
    private class LocalDateEntity : Schema<string>
    {
        [BsonDateTimeOptions(Kind = DateTimeKind.Local)]
        public new DateTime? DeletedAt { get; set; }
    }

    [Attributes.Collection(SoftDelete = true)]
    private class DateOnlyEntity : Schema<string>
    {
        [BsonDateTimeOptions(DateOnly = true)]
        public new DateTime? DeletedAt { get; set; }
    }

    [Attributes.Collection(SoftDelete = true)]
    private class StringDateEntity : Schema<string>
    {
        [BsonDateTimeOptions(Representation = BsonType.String)]
        public new DateTime? DeletedAt { get; set; }
    }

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

    [Theory]
    [InlineData(typeof(IncompatibleEntity))]
    [InlineData(typeof(LocalDateEntity))]
    [InlineData(typeof(DateOnlyEntity))]
    [InlineData(typeof(StringDateEntity))]
    public void SoftDelete_RejectsAnIncompatibleExistingMapping(Type modelType)
    {
        var error = Assert.Throws<BsonSerializationException>(() => BsonSerializer.LookupSerializer(modelType));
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

    [Fact]
    public void SoftDelete_RoundTripsDerivedModelsThroughTheirBaseType()
    {
        var model = new DerivedManagedEntity { Id = "derived" };
        model.MarkDeleted();

        var document = model.ToBsonDocument<ManagedEntity>();
        var restored = Assert.IsType<DerivedManagedEntity>(BsonSerializer.Deserialize<ManagedEntity>(document));

        Assert.Equal(model.Id, restored.Id);
        Assert.Equal(model.DeletedAt!.Value.ToUnixTimeMilliseconds(),
            restored.DeletedAt!.Value.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void SoftDelete_ReadsAndUpdatesAnExistingOffsetMapping()
    {
        var timestamp = new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.FromHours(2));
        var model = new OffsetEntity { Id = "offset", DeletedAt = timestamp };
        Schema<string> schema = model;
        var restored = BsonSerializer.Deserialize<OffsetEntity>(model.ToBsonDocument());

        Assert.Equal(timestamp.UtcDateTime, schema.DeletedAt!.Value.DateTime);
        Assert.Equal(TimeSpan.Zero, schema.DeletedAt.Value.Offset);
        Assert.Equal(timestamp.ToUniversalTime(), restored.DeletedAt);

        model.MarkDeleted();
        Assert.Equal(schema.DeletedAt, model.DeletedAt);
        Assert.NotEqual(timestamp, model.DeletedAt);
        model.MarkRestored();
        Assert.Null(model.DeletedAt);
    }

    [Fact]
    public void SoftDelete_ExposesTheBsonFieldForTypedFilters()
    {
        var registry = BsonSerializer.SerializerRegistry;
        var serializer = registry.GetSerializer<ManagedEntity>();
        var timestamp = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var rendered = Builders<ManagedEntity>.Filter.Eq(model => model.DeletedAt, timestamp)
            .Render(new RenderArgs<ManagedEntity>(serializer, registry));

        Assert.Equal(new BsonDocument("DeletedAt", new BsonDateTime(timestamp.UtcDateTime)), rendered);
        Assert.False(((IBsonDocumentSerializer)serializer).TryGetMemberSerializationInfo("Unknown", out _));
    }

    [Fact]
    public void SoftDelete_PreservesTheMongoDbDocumentId()
    {
        var serializer = Assert.IsAssignableFrom<IBsonIdProvider>(BsonSerializer.LookupSerializer<ManagedEntity>());
        var model = new ManagedEntity();

        serializer.SetDocumentId(model, "assigned");

        Assert.True(serializer.GetDocumentId(model, out var id, out var nominalType, out _));
        Assert.Equal("assigned", model.Id);
        Assert.Equal(model.Id, id);
        Assert.Equal(typeof(string), nominalType);
    }

    [Fact]
    public void SoftDelete_IgnoresUnsupportedTypes()
    {
        var provider = new SoftDeleteSerializationProvider();

        Assert.Null(provider.GetSerializer(typeof(NonSchemaEntity)));
        Assert.Null(provider.GetSerializer(typeof(GenericEntity<>)));
        Assert.IsAssignableFrom<IBsonDocumentSerializer>(provider.GetSerializer(typeof(GenericEntity<int>)));
    }

    [Fact]
    public void SoftDelete_UsesTheMongoDbDiscriminatorWhenStoredAsAnObject()
    {
        var model = new ManagedEntity { Id = "boxed" };
        model.MarkDeleted();

        BsonClassMap.RegisterClassMap<ObjectContainer>(map =>
        {
            map.AutoMap();
            map.GetMemberMap(container => container.Value).SetSerializer(
                new MongoDB.Bson.Serialization.Serializers.ObjectSerializer(type => type == typeof(ManagedEntity)));
        });
        var document = new ObjectContainer { Value = model }.ToBsonDocument();
        var restored = Assert.IsType<ManagedEntity>(BsonSerializer.Deserialize<ObjectContainer>(document).Value);

        Assert.Equal(model.Id, restored.Id);
        Assert.True(restored.IsDeleted);
    }

    private class ObjectContainer
    {
        public object? Value { get; set; }
    }
}
