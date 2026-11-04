using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;
using UnityEngine.InputSystem;

public class MousePointerRayProvider : MonoBehaviour, IPointerRayProvider, IPinpointInteractionInputProvider
{
    [SerializeField] private Camera targetCamera;
    [SerializeField] private int sceneActionMouseButton = 0;
    [SerializeField] private KeyCode saveKey = KeyCode.S;
    [SerializeField] private KeyCode loadKey = KeyCode.L;
    [SerializeField] private KeyCode newSessionKey = KeyCode.N;
    [SerializeField] private KeyCode deleteSelectedKey = KeyCode.Delete;
    [SerializeField] private KeyCode alternateDeleteSelectedKey = KeyCode.Backspace;
    [SerializeField] private KeyCode exportAnalysisKey = KeyCode.E;
    [SerializeField] private KeyCode analyzeWithAiKey = KeyCode.A;
    [SerializeField] private KeyCode togglePlacementModeKey = KeyCode.P;
    [SerializeField] private bool blockSceneActionWhenPointerOverUi = true;

    private void Reset()
    {
        targetCamera = Camera.main;
    }

    public Ray GetPointerRay()
    {
        if (targetCamera == null)
            targetCamera = Camera.main;

        if (targetCamera == null)
        {
            Debug.LogError(
                "MousePointerRayProvider: targetCamera is not assigned.");
            return new Ray(Vector3.zero, Vector3.forward);
        }

        if (Mouse.current == null)
            return new Ray(targetCamera.transform.position,
                        targetCamera.transform.forward);

        Vector2 mousePosition = Mouse.current.position.ReadValue();

        return targetCamera.ScreenPointToRay(mousePosition);
    }

    public bool WasSceneActionRequested()
    {
        if (Mouse.current == null)
            return false;

        return sceneActionMouseButton switch
        {
            0 => Mouse.current.leftButton.wasPressedThisFrame,
            1 => Mouse.current.rightButton.wasPressedThisFrame,
            2 => Mouse.current.middleButton.wasPressedThisFrame,
            _ => false
        };
    }

    private static bool WasKeyPressedThisFrame(KeyCode key)
    {
        if (Keyboard.current == null)
            return false;

        Key mappedKey = key switch
        {
            KeyCode.A => Key.A,
            KeyCode.E => Key.E,
            KeyCode.L => Key.L,
            KeyCode.N => Key.N,
            KeyCode.P => Key.P,
            KeyCode.S => Key.S,
            KeyCode.Delete => Key.Delete,
            KeyCode.Backspace => Key.Backspace,
            _ => Key.None
        };

        if (mappedKey == Key.None)
            return false;

        return Keyboard.current[mappedKey].wasPressedThisFrame;
    }

    public bool WasSaveRequested()
         => WasKeyPressedThisFrame(saveKey);

    public bool WasLoadRequested()
        => WasKeyPressedThisFrame(loadKey);


    public bool WasNewSessionRequested()
     => WasKeyPressedThisFrame(newSessionKey);

    public bool WasDeleteSelectedRequested()
        => WasKeyPressedThisFrame(deleteSelectedKey) || WasKeyPressedThisFrame(alternateDeleteSelectedKey);

    public bool WasExportAnalysisRequested()
        => WasKeyPressedThisFrame(exportAnalysisKey);

    public bool WasAnalyzeWithAiRequested()
        => WasKeyPressedThisFrame(analyzeWithAiKey);

    public bool WasTogglePlacementModeRequested()
        => WasKeyPressedThisFrame(togglePlacementModeKey);

    public bool IsSceneActionBlockedByUi()
    {
        return blockSceneActionWhenPointerOverUi &&
               EventSystem.current != null &&
               EventSystem.current.IsPointerOverGameObject();
    }

    public bool IsTextInputActive()
    {
        if (EventSystem.current == null)
            return false;

        var selected = EventSystem.current.currentSelectedGameObject;
        return selected != null && selected.GetComponent<TMP_InputField>() != null;
    }
}
