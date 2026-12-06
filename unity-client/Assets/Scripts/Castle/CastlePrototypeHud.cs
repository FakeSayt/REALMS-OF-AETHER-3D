using UnityEngine;

namespace RealmsOfAether.Client.Castle
{
    public sealed class CastlePrototypeHud : MonoBehaviour
    {
        private GUIStyle titleStyle;
        private GUIStyle bodyStyle;
        private GUIStyle noteStyle;

        private void OnGUI()
        {
            EnsureStyles();

            const float panelWidth = 350f;
            const float panelHeight = 178f;
            GUI.Box(new Rect(18f, 18f, panelWidth, panelHeight), GUIContent.none);

            GUI.Label(new Rect(34f, 30f, panelWidth - 32f, 32f),
                "REALMS OF AETHER 3D", titleStyle);

            GUI.Label(new Rect(34f, 68f, panelWidth - 32f, 24f),
                "Castle level: 1 / 50", bodyStyle);

            GUI.Label(new Rect(34f, 94f, panelWidth - 32f, 24f),
                "Preview food 1,000   wood 1,000", bodyStyle);

            GUI.Label(new Rect(34f, 120f, panelWidth - 32f, 24f),
                "Preview stone 1,000  gold 1,000", bodyStyle);

            GUI.Label(new Rect(34f, 150f, panelWidth - 32f, 34f),
                "Prototype only — game server not connected", noteStyle);

            GUI.Label(
                new Rect(Screen.width - 310f, Screen.height - 34f, 300f, 24f),
                "Hold RIGHT MOUSE to rotate • Scroll to zoom",
                noteStyle);
        }

        private void EnsureStyles()
        {
            if (titleStyle != null)
            {
                return;
            }

            titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 21,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };

            bodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                normal = { textColor = Color.white }
            };

            noteStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11,
                normal = { textColor = new Color(0.82f, 0.84f, 0.88f) }
            };
        }
    }
}
