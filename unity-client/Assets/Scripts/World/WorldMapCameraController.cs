using UnityEngine;

namespace RealmsOfAether.Client.World
{
    public sealed class WorldMapCameraController : MonoBehaviour
    {
        [SerializeField] private Vector3 pivot = Vector3.zero;
        [SerializeField, Range(12f, 90f)] private float distance = 58f;
        [SerializeField] private float orbitSensitivity = 3f;
        [SerializeField] private float zoomSensitivity = 5f;
        [SerializeField] private float panSensitivity = 0.025f;
        [SerializeField] private float minimumPitch = 28f;
        [SerializeField] private float maximumPitch = 78f;

        private float yaw = 0f;
        private float pitch = 55f;

        private void LateUpdate()
        {
            if (Input.GetMouseButton(1))
            {
                yaw += Input.GetAxis("Mouse X") * orbitSensitivity;
                pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * orbitSensitivity,
                    minimumPitch, maximumPitch);
            }

            if (Input.GetMouseButton(2))
            {
                var right = transform.right;
                var forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                pivot -= right * Input.GetAxis("Mouse X") * distance * panSensitivity;
                pivot -= forward * Input.GetAxis("Mouse Y") * distance * panSensitivity;
            }

            var scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.001f)
                distance = Mathf.Clamp(distance - scroll * zoomSensitivity, 12f, 90f);

            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = pivot + rotation * new Vector3(0f, 0f, -distance);
            transform.LookAt(pivot);
        }
    }
}
