# Unity client setup

1. Install Unity Hub and a Unity 6 editor (the project baseline is 6000.0.0f1).
2. In Unity Hub, choose Add project from disk and select the unity-client folder.
3. Wait for the editor to import scripts.
4. In the Unity menu, choose REALMS OF AETHER > Generate Castle Prototype Scene.
5. Open Assets/Scenes/CastlePrototype.unity and press Play.

The generated scene is a greybox 3D castle prototype with an orbit camera and a development HUD. Hold the right mouse button to rotate and use the mouse wheel to zoom.

The HUD currently displays clearly labelled preview values. It is not connected to the backend. The scene generator creates the scene and materials inside the Unity editor; those generated assets are not present in the repository until they are saved and committed from the editor.
