using System.Text.Json.Serialization.Metadata;

using Hexalith.PolymorphicSerializations;

namespace Hexalith.Works.ArchitectureTests.FitnessTests.Fixtures;

/// <summary>A manual polymorphic mapper fixture for boundary-predicate verification.</summary>
internal sealed class ManualPolymorphicMapperFixture : IPolymorphicSerializationMapper
{
    /// <inheritdoc />
    public Type Base => typeof(Polymorphic);

    /// <inheritdoc />
    public JsonDerivedType JsonDerivedType => new(typeof(PlainNonDurableRecordFixture), nameof(PlainNonDurableRecordFixture));
}
