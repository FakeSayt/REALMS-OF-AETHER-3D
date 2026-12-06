using System;
using System.Globalization;
using UnityEngine;

namespace RealmsOfAether.Client.World
{
    /// <summary>Interpolates a March token using server-issued journey timestamps and hex coordinates.</summary>
    public sealed class MarchJourneyAnimator : MonoBehaviour
    {
        [SerializeField] private float tileSize = HexWorldLayout.DefaultTileSize;
        [SerializeField] private float heightAboveGround = 0.55f;

        private MarchJourneyResponseDto journey;
        private int centerQ;
        private int centerR;

        public void SetMapCenter(int q, int r)
        {
            centerQ = q;
            centerR = r;
            UpdatePosition(DateTimeOffset.UtcNow);
        }

        public void ApplyJourney(MarchJourneyResponseDto serverJourney)
        {
            journey = serverJourney;
            UpdatePosition(DateTimeOffset.UtcNow);
        }

        private void Update()
        {
            if (journey != null) UpdatePosition(DateTimeOffset.UtcNow);
        }

        private void UpdatePosition(DateTimeOffset now)
        {
            if (journey == null) return;

            var origin = HexWorldLayout.AxialToWorld(
                journey.originQ - centerQ, journey.originR - centerR, tileSize);
            var target = HexWorldLayout.AxialToWorld(
                journey.targetQ - centerQ, journey.targetR - centerR, tileSize);

            if (journey.state == "at_target")
            {
                transform.position = target + Vector3.up * heightAboveGround;
                return;
            }
            if (journey.state == "completed")
            {
                transform.position = origin + Vector3.up * heightAboveGround;
                return;
            }

            if (!DateTimeOffset.TryParse(journey.startedAt, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var start)
                || !DateTimeOffset.TryParse(journey.arrivesAt, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var arrival)
                || arrival <= start)
                return;

            var progress = Mathf.Clamp01((float)((now - start).TotalSeconds
                / (arrival - start).TotalSeconds));
            var from = journey.state == "returning" ? target : origin;
            var to = journey.state == "returning" ? origin : target;
            transform.position = Vector3.Lerp(from, to, progress)
                + Vector3.up * heightAboveGround;
        }
    }
}
