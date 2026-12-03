using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using meerkat.Extensions;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Bson.Serialization.Serializers;

namespace meerkat.Serialization;

internal sealed class SoftDeleteSerializationProvider : IBsonSerializationProvider
{
    // BSON mapping can be requested before Meerkat.Connect.
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => BsonSerializer.RegisterSerializationProvider(new SoftDeleteSerializationProvider());

    public IBsonSerializer? GetSerializer(Type type)
    {
        if (type.ContainsGenericParameters || !type.ShouldSoftDelete())
            return null;

        for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            if (!baseType.IsGenericType || baseType.GetGenericTypeDefinition() != typeof(Schema<>))
                continue;

            var serializer = typeof(SoftDeleteSerializer<,>).MakeGenericType(type, baseType.GetGenericArguments()[0]);
            try
            {
                return (IBsonSerializer)Activator.CreateInstance(serializer, BsonClassMap.LookupClassMap(type))!;
            }
            catch (TargetInvocationException exception) when (exception.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
        }

        return null;
    }
}

internal interface ISoftDeleteSerializer
{
    DateTimeOffset? GetDeletedAt(object model, DateTimeOffset? fallback);
    void SetDeletedAt(object model, DateTimeOffset? value);
}

internal sealed class SoftDeleteSerializer<TSchema, TId> : SerializerBase<TSchema>, IBsonDocumentSerializer,
    IBsonIdProvider, IBsonPolymorphicSerializer, IHasDiscriminatorConvention, ISoftDeleteSerializer
    where TSchema : Schema<TId> where TId : IEquatable<TId>
{
    private static int _adoptionLogged;
    private readonly BsonClassMapSerializer<TSchema> _serializer;
    private readonly BsonMemberMap? _existingMember;

    public SoftDeleteSerializer(BsonClassMap classMap)
    {
        _serializer = new BsonClassMapSerializer<TSchema>(classMap);
        foreach (var member in classMap.AllMemberMaps)
        {
            if (member.ElementName != Meerkat.SoftDeleteField)
                continue;

            if (member.IsReadOnly || member.IsRequired || member.DefaultValue != null || !IsCompatible(member.GetSerializer()))
                throw new BsonSerializationException(
                    $"Soft delete on '{typeof(TSchema).FullName}' requires '{Meerkat.SoftDeleteField}' to map to a writable nullable timestamp serialized as a BSON DateTime.");

            _existingMember = member;
            if (Interlocked.Exchange(ref _adoptionLogged, 1) == 0)
                Trace.TraceInformation("Meerkat soft delete is using the existing {0} mapping on {1}.",
                    Meerkat.SoftDeleteField, typeof(TSchema).FullName);
            break;
        }
    }

    public IDiscriminatorConvention DiscriminatorConvention => _serializer.GetDiscriminatorConvention();

    public bool IsDiscriminatorCompatibleWithObjectSerializer =>
        ((IBsonPolymorphicSerializer)_serializer).IsDiscriminatorCompatibleWithObjectSerializer;

    public override TSchema Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        if (_existingMember != null || context.Reader.GetCurrentBsonType() != BsonType.Document)
            return _serializer.Deserialize(context, args);

        if (DiscriminatorConvention.GetActualType(context.Reader, typeof(TSchema)) != typeof(TSchema))
            return _serializer.Deserialize(context, args);

        // The driver shares inherited member maps across derived types. Handle this field
        // here so ordinary models keep the driver's standard class mapping.
        var document = BsonDocumentSerializer.Instance.Deserialize(context);
        document.TryGetValue(Meerkat.SoftDeleteField, out var deletedAt);
        document.Remove(Meerkat.SoftDeleteField);

        using var reader = new BsonDocumentReader(document);
        var model = _serializer.Deserialize(BsonDeserializationContext.CreateRoot(reader), args);
        if (deletedAt != null && !deletedAt.IsBsonNull)
            model.DeletedAt = DateTimeOffset.FromUnixTimeMilliseconds(deletedAt.AsBsonDateTime.MillisecondsSinceEpoch);

        return model;
    }

    public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, TSchema value)
    {
        if (_existingMember != null || value == null || value.GetType() != typeof(TSchema) ||
            value.DeletedAt is not DateTimeOffset deletedAt)
        {
            _serializer.Serialize(context, args, value!);
            return;
        }

        var document = new BsonDocument();
        using var writer = new BsonDocumentWriter(document);
        _serializer.Serialize(BsonSerializationContext.CreateRoot(writer), args, value);
        document.Add(Meerkat.SoftDeleteField, new BsonDateTime(deletedAt.UtcDateTime));
        BsonDocumentSerializer.Instance.Serialize(context, document);
    }

    public bool TryGetMemberSerializationInfo(string memberName, out BsonSerializationInfo serializationInfo)
    {
        if (_serializer.TryGetMemberSerializationInfo(memberName, out serializationInfo))
            return true;

        if (memberName != nameof(Schema<TId>.DeletedAt))
            return false;

        serializationInfo = new BsonSerializationInfo(Meerkat.SoftDeleteField,
            new UtcNullableDateTimeOffsetSerializer(), typeof(DateTimeOffset?));
        return true;
    }

    public bool GetDocumentId(object document, out object id, out Type idNominalType, out IIdGenerator idGenerator) =>
        _serializer.GetDocumentId(document, out id, out idNominalType, out idGenerator);

    public void SetDocumentId(object document, object id) => _serializer.SetDocumentId(document, id);

    public DateTimeOffset? GetDeletedAt(object model, DateTimeOffset? fallback)
    {
        if (_existingMember == null)
            return fallback;

        return _existingMember.Getter(model) switch
        {
            DateTime value => new DateTimeOffset(value.ToUniversalTime()),
            DateTimeOffset value => value.ToUniversalTime(),
            _ => null
        };
    }

    public void SetDeletedAt(object model, DateTimeOffset? value)
    {
        if (_existingMember?.MemberType == typeof(DateTime?))
            _existingMember.Setter(model, value?.UtcDateTime);
        else
            _existingMember?.Setter(model, value);
    }

    private static bool IsCompatible(IBsonSerializer serializer) =>
        serializer is NullableSerializer<DateTime> { ValueSerializer: DateTimeSerializer
            { Representation: BsonType.DateTime, DateOnly: false, Kind: DateTimeKind.Utc } }
        || serializer is UtcNullableDateTimeOffsetSerializer;
}
