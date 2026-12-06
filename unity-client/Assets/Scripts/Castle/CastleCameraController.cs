using UnityEngine;

namespace RealmsOfAether.Client.Castle
{
    public sealed class CastleCameraController : MonoBehaviour
    {
        [SerializeField] private Vector3 pivot = new Vector3(0f, 1.5f, 0f);
        [SerializeField, Range(8f, 35f)] private float distance = 17f;
        [SerializeField] private float orbitSensitivity = 3.5f;
        [SerializeField] private float zoomSensitivity = 4f;
        [SerializeField] private float minimumPitch = 15f;
        [SerializeField] private float maximumPitch = 65f;

        private float yaw;
        private float pitch = 28f;

        private void LateUpdate()
        {
            if (Input.GetMouseButton(1))
            {
                yaw += Input.GetAxis("Mouse X") * orbitSensitivity;
                pitch -= Input.GetAxis("Mouse Y") * orbitSensitivity;
                pitch = Mathf.Clamp(pitch, minimumPitch, maximumPitch);
            }

            var scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.001f)
            {
                distance = Mathf.Clamp(
                    distance - scroll * zoomSensitivity,
                    8f,
                    35f);
            }

            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = pivot + rotation * new Vector3(0f, 0f, -distance);
            transform.LookAt(pivot);
        }
    }
}
