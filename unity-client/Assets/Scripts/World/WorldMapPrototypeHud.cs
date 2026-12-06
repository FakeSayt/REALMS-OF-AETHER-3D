using UnityEngine;

namespace RealmsOfAether.Client.World
{
    public sealed class WorldMapPrototypeHud : MonoBehaviour
    {
        private GUIStyle titleStyle;
        private GUIStyle bodyStyle;
        private GUIStyle noteStyle;

        private void OnGUI()
        {
            EnsureStyles();
            GUI.Box(new Rect(18f, 18f, 390f, 150f), GUIContent.none);
            GUI.Label(new Rect(34f, 28f, 360f, 32f), "REALMS OF AETHER 3D  •  WORLD", titleStyle);
            GUI.Label(new Rect(34f, 66f, 350f, 23f), "Hex world prototype  |  Neutral PvE & resources", bodyStyle);
            GUI.Label(new Rect(34f, 93f, 350f, 23f), "Right mouse: orbit   •   Middle mouse: pan", bodyStyle);
            GUI.Label(new Rect(34f, 119f, 350f, 23f), "Mouse wheel: zoom", bodyStyle);
            GUI.Label(new Rect(18f, Screen.height - 30f, 520f, 22f),
                "Prototype scene — use the account panel below to log in and load server map data", noteStyle);
        }

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18, fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };
            bodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13, normal = { textColor = Color.white }
            };
            noteStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11, normal = { textColor = new Color(0.82f, 0.84f, 0.88f) }
            };
        }
    }
}
