namespace Realms.Core.Military
{
    public sealed class MarchFormation
    {
        private readonly Guid?[] immortalSlots;

        public Guid MarchId { get; }
        public Guid CharacterId { get; }
        public Guid? DragonId { get; }
        public IReadOnlyList<Guid?> ImmortalSlots => Array.AsReadOnly(immortalSlots);

        public MarchFormation(
            Guid marchId,
            Guid characterId,
            Guid? dragonId,
            IEnumerable<Guid?> immortalSlots)
        {
            if (marchId == Guid.Empty)
            {
                throw new ArgumentException("March id is required.", nameof(marchId));
            }

            if (characterId == Guid.Empty)
            {
                throw new ArgumentException("Character id is required.", nameof(characterId));
            }

            ArgumentNullException.ThrowIfNull(immortalSlots);

            MarchId = marchId;
            CharacterId = characterId;
            DragonId = dragonId;
            this.immortalSlots = immortalSlots.ToArray();
        }
    }

    public sealed record FormationValidationResult(IReadOnlyList<string> Errors)
    {
        public bool IsValid => Errors.Count == 0;
    }

    public static class MarchFormationValidator
    {
        public static FormationValidationResult Validate(
            MarchFormation formation,
            IReadOnlySet<Guid> ownedImmortalIds,
            IReadOnlySet<Guid> immortalsAssignedToOtherMarches,
            IReadOnlySet<Guid> ownedDragonIds,
            IReadOnlySet<Guid> dragonsAssignedToOtherMarches)
        {
            ArgumentNullException.ThrowIfNull(formation);
            ArgumentNullException.ThrowIfNull(ownedImmortalIds);
            ArgumentNullException.ThrowIfNull(immortalsAssignedToOtherMarches);
            ArgumentNullException.ThrowIfNull(ownedDragonIds);
            ArgumentNullException.ThrowIfNull(dragonsAssignedToOtherMarches);

            var errors = new List<string>();
            var slots = formation.ImmortalSlots;

            if (slots.Count != 5)
            {
                errors.Add("A March must contain exactly five Immortal slots.");
            }

            var assignedInThisFormation = new HashSet<Guid>();

            for (var index = 0; index < slots.Count; index++)
            {
                if (slots[index] is not Guid immortalId || immortalId == Guid.Empty)
                {
                    errors.Add($"Immortal slot {index + 1} is empty.");
                    continue;
                }

                if (!assignedInThisFormation.Add(immortalId))
                {
                    errors.Add($"Immortal {immortalId} appears more than once in this formation.");
                }

                if (!ownedImmortalIds.Contains(immortalId))
                {
                    errors.Add($"Immortal {immortalId} is not owned by this character.");
                }

                if (immortalsAssignedToOtherMarches.Contains(immortalId))
                {
                    errors.Add($"Immortal {immortalId} is already assigned to another March.");
                }
            }

            if (formation.DragonId is Guid dragonId)
            {
                if (!ownedDragonIds.Contains(dragonId))
                {
                    errors.Add($"Dragon {dragonId} is not owned by this character.");
                }

                if (dragonsAssignedToOtherMarches.Contains(dragonId))
                {
                    errors.Add($"Dragon {dragonId} is already assigned to another March.");
                }
            }

            return new FormationValidationResult(errors);
        }
    }
}
