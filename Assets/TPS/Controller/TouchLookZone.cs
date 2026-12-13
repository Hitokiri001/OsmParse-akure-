// TouchLookZone.cs
// Transparent UI drag surface for mobile third-person camera look.
//
// Place this on an Image in the existing screen-space Canvas. The Image must
// have Raycast Target enabled and be behind the joystick/buttons in Canvas
// sibling order, so the controls continue to receive their own touches. The
// Input System UI Input Module must use "All Pointers As Is"; that allows one
// finger on the joystick and a second finger here.

using UnityEngine;
using UnityEngine.EventSystems;

public class TouchLookZone : MonoBehaviour,
    IPointerDownHandler,
    IDragHandler,
    IPointerUpHandler
{
    [Header("Sensitivity")]
    [Tooltip("Multiplies the raw screen-pixel drag delta before it is supplied " +
             "to Cinemachine. Tune this together with the FreeLook X/Y Axis " +
             "Max Speed values.")]
    public float Sensitivity = 0.15f;

    Vector2 _accumulatedDelta;
    Vector2 _lastPointerPosition;
    int _activePointerId = int.MinValue;

    /// <summary>
    /// Returns and clears the look delta collected since the previous frame.
    /// MobileInputReader is the sole consumer of this method.
    /// </summary>
    public Vector2 ConsumeDelta()
    {
        Vector2 result = _accumulatedDelta;
        _accumulatedDelta = Vector2.zero;
        return result;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        // One look finger at a time. Keeping its pointer id prevents another
        // right-side touch from changing the baseline and causing a camera
        // jump while the first finger is still dragging.
        if (_activePointerId != int.MinValue)
            return;

        _activePointerId = eventData.pointerId;
        _lastPointerPosition = eventData.position;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.pointerId != _activePointerId)
            return;

        Vector2 delta = eventData.position - _lastPointerPosition;
        _lastPointerPosition = eventData.position;
        _accumulatedDelta += delta * Sensitivity;
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.pointerId == _activePointerId)
            _activePointerId = int.MinValue;
    }

    void OnDisable()
    {
        _activePointerId = int.MinValue;
        _accumulatedDelta = Vector2.zero;
    }
}
