using UnityEngine;

[RequireComponent(typeof(Camera))]
public sealed class OrbitCamera : MonoBehaviour
{
    public Vector3 pivot = new Vector3(0f, 1.35f, 5.3f);
    public float homeDistance = 6.9f;
    private float yaw, pitch, distance;

    private void Awake() => ResetView();

    public void ResetView()
    {
        yaw = 0f;
        pitch = 0f;
        distance = homeDistance;
        ApplyPose();
    }

    private void Update()
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        var keyboard = UnityEngine.InputSystem.Keyboard.current;
        if (keyboard != null && keyboard.rKey.wasPressedThisFrame) ResetView();
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse == null) return;
        if (mouse.leftButton.isPressed || mouse.rightButton.isPressed)
        {
            // The original Mouse X/Y axes used a sensitivity of 0.1.
            Vector2 delta = mouse.delta.ReadValue() * 0.3f;
            Orbit(delta.x, -delta.y);
        }
        float scroll = mouse.scroll.ReadValue().y;
#else
        if (Input.GetKeyDown(KeyCode.R)) ResetView();
        if (Input.GetMouseButton(0) || Input.GetMouseButton(1))
            Orbit(Input.GetAxisRaw("Mouse X") * 3f, -Input.GetAxisRaw("Mouse Y") * 3f);
        float scroll = Input.mouseScrollDelta.y;
#endif
        if (scroll != 0f) Zoom(scroll);
    }

    public void Orbit(float horizontal, float vertical)
    {
        yaw += horizontal;
        pitch = Mathf.Clamp(pitch + vertical, -80f, 80f);
        ApplyPose();
    }

    public void Zoom(float steps)
    {
        distance = Mathf.Clamp(distance * Mathf.Exp(-steps * 0.13f), 0.45f, 30f);
        ApplyPose();
    }

    private void ApplyPose()
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        transform.SetPositionAndRotation(pivot - rotation * Vector3.forward * distance, rotation);
    }
}
