// CinemachineTouchInputProvider.cs
// Feeds MobileInputReader's LookInput into a Cinemachine 2.x virtual camera
// (CinemachineFreeLook or CinemachineVirtualCamera) via Cinemachine's own
// custom-input hook: AxisState.IInputAxisProvider. Once a MonoBehaviour
// implementing this interface is present on the same GameObject as the
// vcam, Cinemachine automatically queries it instead of the legacy Input
// Manager axis lookup — no other vcam Inspector changes required.
//
// Attach this to the SAME GameObject as your CinemachineFreeLook (or
// CinemachineVirtualCamera). Axis 0 = X (horizontal orbit/heading), axis 1 =
// Y (FreeLook's vertical rig blend; unused by a plain CinemachineVirtualCamera,
// which only has one axis).
//
// Actual look SPEED/sensitivity should be tuned on the vcam itself — X Axis
// / Y Axis "Max Speed" in the Inspector — that's Cinemachine's intended
// place for it. This script only supplies the raw per-frame input value.
 
using Cinemachine;
using UnityEngine;
 
public class CinemachineTouchInputProvider : MonoBehaviour, AxisState.IInputAxisProvider
{
    [Tooltip("The MobileInputReader supplying LookInput. Auto-found in the " +
             "scene if not assigned.")]
    public MobileInputReader InputReader;
 
    [Tooltip("Flip vertical look direction. FreeLook's Y axis is a rig blend " +
             "(0 = bottom rig, 1 = top rig), not a direct pitch value, so " +
             "which drag direction reads as 'natural' depends on your rig " +
             "heights/radii — test both and pick whichever feels right.")]
    public bool InvertY = false;
 
    void Awake()
    {
        if (InputReader == null)
            InputReader = FindObjectOfType<MobileInputReader>();
    }
 
    public float GetAxisValue(int axis)
    {
        if (InputReader == null) return 0f;
 
        return MapLookAxis(InputReader.LookInput, axis, InvertY);
    }
 
    public static float MapLookAxis(Vector2 look, int axis, bool invertY)
    {
        switch (axis)
        {
            case 0:  return look.x;                     // X Axis — horizontal orbit
            case 1:  return invertY ? -look.y : look.y;  // Y Axis — FreeLook rig blend
            default: return 0f;
        }
    }
}
