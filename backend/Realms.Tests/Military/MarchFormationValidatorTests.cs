using Realms.Core.Military;

namespace Realms.Tests.Military
{
    public sealed class MarchFormationValidatorTests
    {
        [Fact]
        public void Validate_AcceptsFiveOwnedUniqueImmortals()
        {
            var ids = Enumerable.Range(1, 5).Select(_ => Guid.NewGuid()).ToArray();
            var formation = new MarchFormation(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                ids.Select(id => (Guid?)id));

            var result = MarchFormationValidator.Validate(
                formation,
                new HashSet<Guid>(ids),
                new HashSet<Guid>(),
                new HashSet<Guid>(),
                new HashSet<Guid>());

            Assert.True(result.IsValid);
        }

        [Fact]
        public void Validate_RejectsDuplicateImmortal()
        {
            var ids = Enumerable.Range(1, 4).Select(_ => Guid.NewGuid()).ToArray();
            var formation = new MarchFormation(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                new Guid?[] { ids[0], ids[1], ids[2], ids[3], ids[0] });

            var result = MarchFormationValidator.Validate(
                formation,
                new HashSet<Guid>(ids),
                new HashSet<Guid>(),
                new HashSet<Guid>(),
                new HashSet<Guid>());

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("more than once"));
        }

        [Fact]
        public void Validate_RejectsImmortalAssignedToAnotherMarch()
        {
            var ids = Enumerable.Range(1, 5).Select(_ => Guid.NewGuid()).ToArray();
            var formation = new MarchFormation(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                ids.Select(id => (Guid?)id));

            var result = MarchFormationValidator.Validate(
                formation,
                new HashSet<Guid>(ids),
                new HashSet<Guid> { ids[0] },
                new HashSet<Guid>(),
                new HashSet<Guid>());

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("another March"));
        }
    }
}
