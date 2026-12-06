using UnityEngine;

namespace RealmsOfAether.Client.World
{
    /// <summary>Connects world-map API events to the local March token animator.</summary>
    public sealed class WorldMapMarchBinding : MonoBehaviour
    {
        [SerializeField] private WorldMapApiClient apiClient;
        [SerializeField] private MarchJourneyAnimator marchAnimator;

        private void Awake()
        {
            if (apiClient == null) apiClient = GetComponent<WorldMapApiClient>();
            if (marchAnimator == null) marchAnimator = GetComponent<MarchJourneyAnimator>();
        }

        private void OnEnable()
        {
            if (apiClient == null) return;
            apiClient.MapLoaded += OnMapLoaded;
            apiClient.JourneyUpdated += OnJourneyUpdated;
        }

        private void OnDisable()
        {
            if (apiClient == null) return;
            apiClient.MapLoaded -= OnMapLoaded;
            apiClient.JourneyUpdated -= OnJourneyUpdated;
        }

        private void OnMapLoaded(WorldMapResponseDto map)
        {
            if (map != null && marchAnimator != null)
                marchAnimator.SetMapCenter(map.centerQ, map.centerR);
        }

        private void OnJourneyUpdated(MarchJourneyResponseDto journey)
        {
            if (journey != null && marchAnimator != null)
                marchAnimator.ApplyJourney(journey);
        }
    }
}
