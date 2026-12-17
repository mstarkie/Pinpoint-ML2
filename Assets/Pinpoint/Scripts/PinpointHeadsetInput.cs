using System.Collections;
using MagicLeap.Android;
using MagicLeap.Examples;
using MagicLeap.OpenXR.Features.Meshing;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.MagicLeap;
/**
    Reads the Magic Leap controller’s pointing pose and converts it to Unity world coordinates. It routes the 
    trigger to the existing scene action and the bumper to Place/Select and the menu button to menu visibility. It also 
    requests spatial mapping permission and starts an ARMeshManager with the Meshing example’s collider prefab.
*/
public sealed class PinpointHeadsetInput : MonoBehaviour, IPointerRayProvider, IPinpointInteractionInputProvider, IMarkerMenuPresenter
{
    [SerializeField] private Camera headsetCamera;
    [SerializeField] private MeshFilter meshPrefab;
    [SerializeField] private RectTransform markerCanvas;
    [SerializeField] private Vector3 markerCanvasOffset = new(0f, 0.07f, 0.9f);

    [SerializeField] private string transcriptionUrl = "http://192.168.86.50:8080/api/v1/transcriptions";

    [SerializeField] private string observationReviewUrl = "http://192.168.86.50:8081/api/v1/observation-reviews";
    [SerializeField] private int observationReviewTimeoutSeconds = 360;
    [SerializeField] private string operationProposalUrl = "http://192.168.86.50:8081/api/v1/operation-proposals";
    [SerializeField] private string servicesBaseUrl = "http://192.168.86.50:8082";
    [Tooltip("Approximate scrolling distance for a full vertical touchpad swipe while aiming at Notes.")]
    [SerializeField, Min(0.1f)] private float notesScrollLinesPerSwipe = 12f;

    private PinpointNoteDictation noteDictation;
    private PinpointObservationReview observationReview;
    private PinpointOperationWorkflow operationWorkflow;
    private bool dictationVoicePaused;
    private MagicLeapController controller;
    private XROrigin xrOrigin;
    private XRRayInteractor uiRayInteractor;
    private MarkerDetailsPanel markerDetailsPanel;
    private XRGrabInteractable menuGrab;
    private BoxCollider menuGrabCollider;
    private GameObject meshHost;
    private ARMeshManager meshManager;
    private ARAnchorManager anchorManager;
    private bool addedAnchorManager;
    private MLVoiceIntentsConfiguration markerVoiceConfiguration;
    private bool markerVoiceStarted;
    private bool triggerPressed;
    private bool bumperPressed;
    private bool positionMenuOnNextFrame = true;
    private InputAction notesTouchPositionAction;
    private InputAction notesTouchAction;
    private bool hasPreviousNotesTouch;
    private Vector2 previousNotesTouch;
    private PinpointMarkerModel notesScrollingMarker;
    private bool scrollingOperationProposal;

    private IEnumerator Start()
    {
        if (Application.isEditor)
            yield break;

        xrOrigin = headsetCamera != null ? headsetCamera.GetComponentInParent<XROrigin>() : null;
        if (xrOrigin == null || xrOrigin.CameraFloorOffsetObject == null || meshPrefab == null)
        {
            Debug.LogError("Pinpoint needs an XR Origin and spatial mesh prefab.", this);
            yield break;
        }

        var meshing = OpenXRSettings.Instance?.GetFeature<MagicLeapMeshingFeature>();
        if (meshing == null || !meshing.enabled)
        {
            Debug.LogError("Enable Magic Leap Meshing for Pinpoint.", this);
            yield break;
        }

        uiRayInteractor = xrOrigin.GetComponentInChildren<XRRayInteractor>();
        if (markerCanvas != null)
            markerDetailsPanel = markerCanvas.GetComponentInChildren<MarkerDetailsPanel>(true);
        if (markerDetailsPanel != null)
        {
            noteDictation = markerDetailsPanel.gameObject.AddComponent<PinpointNoteDictation>();
            noteDictation.Initialize(markerDetailsPanel, transcriptionUrl, SetDictationRecording);
            observationReview = markerDetailsPanel.gameObject.AddComponent<PinpointObservationReview>();
            observationReview.Initialize(markerDetailsPanel, observationReviewUrl, observationReviewTimeoutSeconds, noteDictation);
            operationWorkflow = gameObject.AddComponent<PinpointOperationWorkflow>();
            operationWorkflow.Initialize(markerDetailsPanel, markerCanvas, operationProposalUrl, servicesBaseUrl,
                observationReviewTimeoutSeconds, noteDictation, observationReview);
        }
        CreateMenuGrabHandle();
        Permissions.RequestPermission(Permissions.VoiceInput, StartMarkerVoice,
            permission => Debug.LogWarning($"Pinpoint voice permission denied: {permission}.", this));
        controller = MagicLeapController.Instance;
        InitializeNotesScrolling();
        controller.TriggerPressed += OnTrigger;
        controller.BumperPressed += OnBumper;
        controller.MenuPressed += OnMenu;

        yield return new WaitUntil(MagicLeap.Examples.Utils.AreSubsystemsLoaded<XRMeshSubsystem>);
        anchorManager = xrOrigin.GetComponent<ARAnchorManager>();
        if (anchorManager == null)
        {
            anchorManager = xrOrigin.gameObject.AddComponent<ARAnchorManager>();
            addedAnchorManager = true;
        }

        Permissions.RequestPermission(Permissions.SpatialMapping,
            _ => StartMeshing(meshing),
            permission => Debug.LogWarning($"Pinpoint cannot scan surfaces without {permission}.", this));
    }

    private void SetDictationRecording(bool recording)
    {
        if (this == null || !markerVoiceStarted)
            return;

        if (recording && !dictationVoicePaused)
        {
            dictationVoicePaused = MLVoice.Stop().IsOk;
        }
        else if (!recording && dictationVoicePaused)
        {
            var result = MLVoice.SetupVoiceIntents(markerVoiceConfiguration);
            dictationVoicePaused = false;
            if (!result.IsOk)
                Debug.LogWarning($"Unable to resume marker voice commands: {result}.", this);
        }
    }

    private void StartMarkerVoice(string permission)
    {
        if (this == null || !isActiveAndEnabled || markerVoiceStarted)
            return;

        if (!MLVoice.VoiceEnabled)
        {
            Debug.LogWarning("Enable Voice in Settings > Magic Leap Inputs > Voice to use severity and status commands.", this);
            return;
        }

        markerVoiceConfiguration = ScriptableObject.CreateInstance<MLVoiceIntentsConfiguration>();
        markerVoiceConfiguration.AutoAllowAllSystemIntents = true;
        foreach (MarkerSeverity severity in System.Enum.GetValues(typeof(MarkerSeverity)))
        {
            markerVoiceConfiguration.VoiceCommandsToAdd.Add(
                new MLVoiceIntentsConfiguration.CustomVoiceIntents
                {
                    Id = 1000u + (uint)severity,
                    Value = "severity " + severity.ToString().ToLowerInvariant()
                });
        }

        foreach (MarkerStatus status in System.Enum.GetValues(typeof(MarkerStatus)))
        {
            string phrase = status == MarkerStatus.InProgress ? "in progress" : status.ToString().ToLowerInvariant();
            markerVoiceConfiguration.VoiceCommandsToAdd.Add(
                new MLVoiceIntentsConfiguration.CustomVoiceIntents
                {
                    Id = 2000u + (uint)status,
                    Value = "status " + phrase
                });
        }

        string[] operationCommands = { "create inspection report", "upload inspection report", "mail inspection report",
            "confirm operation", "cancel operation", "email inspection report" };
        for (int i = 0; i < operationCommands.Length; i++)
            markerVoiceConfiguration.VoiceCommandsToAdd.Add(new MLVoiceIntentsConfiguration.CustomVoiceIntents
                { Id = 3000u + (uint)i, Value = operationCommands[i] });

        MLResult result = MLVoice.SetupVoiceIntents(markerVoiceConfiguration);
        if (!result.IsOk)
        {
            Debug.LogWarning($"Pinpoint voice setup failed: {result}.", this);
            Destroy(markerVoiceConfiguration);
            markerVoiceConfiguration = null;
            return;
        }

        markerVoiceStarted = true;
        MLVoice.OnVoiceEvent += OnMarkerVoice;
        Debug.Log("Pinpoint voice ready. Say severity low, severity medium, severity high, severity critical, status open, status in progress, status blocked, or status closed.", this);
        Debug.Log("Pinpoint operations ready: create inspection report, upload inspection report, mail inspection report, confirm operation, cancel operation.", this);
    }

    private void OnMarkerVoice(in bool wasSuccessful, in MLVoice.IntentEvent voiceEvent)
    {
        if (!wasSuccessful || !isActiveAndEnabled || markerDetailsPanel == null)
            return;

        if (voiceEvent.EventID >= 3000u && voiceEvent.EventID <= 3005u && operationWorkflow != null)
        {
            if (voiceEvent.EventID == 3003u) operationWorkflow.Confirm();
            else if (voiceEvent.EventID == 3004u) operationWorkflow.Cancel();
            else
            {
                ShowMarkerMenu();
                operationWorkflow.RequestOperation(voiceEvent.EventID == 3000u ? "createInspectionReport" :
                    voiceEvent.EventID == 3001u ? "uploadInspectionReport" : "emailInspectionReport");
            }
            return;
        }
        if (operationWorkflow != null && operationWorkflow.IsOpen)
            return;
        if (voiceEvent.EventID >= 1000u && voiceEvent.EventID <= 1003u)
            markerDetailsPanel.SetSeverityFromVoice((MarkerSeverity)(voiceEvent.EventID - 1000u));
        else if (voiceEvent.EventID >= 2000u && voiceEvent.EventID <= 2003u)
            markerDetailsPanel.SetStatusFromVoice((MarkerStatus)(voiceEvent.EventID - 2000u));
    }

    private void CreateMenuGrabHandle()
    {
        if (markerCanvas == null)
            return;

        var handle = new GameObject("MenuGrabHandle", typeof(RectTransform), typeof(Image), typeof(BoxCollider));
        var handleRect = (RectTransform)handle.transform;
        handleRect.SetParent(markerCanvas, false);
        handleRect.anchorMin = new Vector2(0.5f, 1f);
        handleRect.anchorMax = new Vector2(0.5f, 1f);
        handleRect.pivot = new Vector2(0.5f, 0f);
        handleRect.anchoredPosition = new Vector2(0f, 12f);
        handleRect.sizeDelta = new Vector2(400f, 48f);
        var background = handle.GetComponent<Image>();
        background.color = new Color(0.15f, 0.3f, 0.4f, 0.95f);
        background.raycastTarget = false;

        var labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        var labelRect = (RectTransform)labelObject.transform;
        labelRect.SetParent(handleRect, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.sizeDelta = Vector2.zero;
        var label = labelObject.GetComponent<TextMeshProUGUI>();
        var existingText = markerCanvas.GetComponentInChildren<TMP_Text>(true);
        if (existingText != null)
            label.font = existingText.font;
        label.text = "Hold trigger to move menu";
        label.fontSize = 22f;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;

        menuGrabCollider = handle.GetComponent<BoxCollider>();
        menuGrabCollider.size = new Vector3(400f, 48f, 20f);
        menuGrabCollider.center = new Vector3(0f, 24f, 0f);
        var body = markerCanvas.gameObject.AddComponent<Rigidbody>();
        body.useGravity = false;
        body.isKinematic = true;
        menuGrab = markerCanvas.gameObject.AddComponent<XRGrabInteractable>();
        menuGrab.enabled = false;
        menuGrab.colliders.Clear();
        menuGrab.colliders.Add(menuGrabCollider);
        menuGrab.useDynamicAttach = true;
        menuGrab.trackRotation = false;
        menuGrab.throwOnDetach = false;
        menuGrab.attachEaseInTime = 0f;
        menuGrab.movementType = XRGrabInteractable.MovementType.Instantaneous;
        menuGrab.enabled = true;
    }

    private bool IsMenuGrabTargeted()
    {
        if (menuGrab == null || !menuGrab.isActiveAndEnabled)
            return false;

        return menuGrab.isSelected ||
            menuGrabCollider.Raycast(GetPointerRay(), out _, 30f);
    }

    private void LateUpdate()
    {
        UpdateNotesScrolling();

        if (markerCanvas == null || !markerCanvas.gameObject.activeInHierarchy || headsetCamera == null)
            return;

        Transform view = headsetCamera.transform;
        if (menuGrab != null && menuGrab.isSelected)
        {
            Vector3 facingDirection = Vector3.ProjectOnPlane(markerCanvas.position - view.position, Vector3.up);
            if (facingDirection.sqrMagnitude > 0.0001f)
                markerCanvas.rotation = Quaternion.LookRotation(facingDirection, Vector3.up);
        }

        if (!positionMenuOnNextFrame)
            return;

        Vector3 levelForward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
        if (levelForward.sqrMagnitude < 0.0001f)
            levelForward = Vector3.Cross(view.right, Vector3.up);

        Quaternion levelRotation = Quaternion.LookRotation(levelForward, Vector3.up);
        markerCanvas.SetPositionAndRotation(view.TransformPoint(markerCanvasOffset), levelRotation);
        positionMenuOnNextFrame = false;
    }

    private void InitializeNotesScrolling()
    {
        var inputManager = xrOrigin.GetComponent<InputActionManager>();
        if (inputManager != null)
        {
            foreach (var asset in inputManager.actionAssets)
            {
                if (asset == null)
                    continue;
                var position = asset.FindAction("Controller/Trackpad", false);
                var touch = asset.FindAction("Controller/TrackpadTouch", false);
                if (position == null || touch == null)
                    continue;
                notesTouchPositionAction = position;
                notesTouchAction = touch;
                return;
            }
        }
        Debug.LogWarning("Pinpoint Notes scrolling needs Controller/Trackpad and Controller/TrackpadTouch actions.", this);
    }

    private void UpdateNotesScrolling()
    {
        bool proposalTarget = operationWorkflow != null && operationWorkflow.IsOpen;
        if (controller == null || !controller.IsTracked || notesTouchPositionAction == null || notesTouchAction == null ||
            markerCanvas == null || !markerCanvas.gameObject.activeInHierarchy || markerDetailsPanel == null ||
            notesTouchAction.ReadValue<float>() < 0.5f || IsMenuGrabTargeted() ||
            (proposalTarget ? !operationWorkflow.IsScrollTargeted(GetPointerRay()) : !markerDetailsPanel.IsNotesTargeted(GetPointerRay())))
        {
            hasPreviousNotesTouch = false;
            notesScrollingMarker = null;
            return;
        }

        Vector2 touch = notesTouchPositionAction.ReadValue<Vector2>();
        var selectedMarker = markerDetailsPanel.SelectedMarker;
        if (!hasPreviousNotesTouch || notesScrollingMarker != selectedMarker || scrollingOperationProposal != proposalTarget)
        {
            // First contact only establishes the origin. A new touch/target must not jump the text.
            previousNotesTouch = touch;
            hasPreviousNotesTouch = true;
            notesScrollingMarker = selectedMarker;
            scrollingOperationProposal = proposalTarget;
            return;
        }

        float delta = touch.y - previousNotesTouch.y;
        previousNotesTouch = touch;
        // The pad spans -1..1. A full upward swipe reads farther down the document.
        float lines = delta * notesScrollLinesPerSwipe * 0.5f;
        if (proposalTarget) operationWorkflow.ScrollProposal(lines);
        else markerDetailsPanel.ScrollNotes(lines);
    }

    private void OnDisable()
    {
        hasPreviousNotesTouch = false;
        notesScrollingMarker = null;
    }

    private void StartMeshing(MagicLeapMeshingFeature meshing)
    {
        if (this == null || !isActiveAndEnabled || meshHost != null)
            return;

        meshing.MeshRenderMode = MeshingMode.Triangles;
        meshHost = new GameObject("Pinpoint Spatial Mesh");
        meshHost.SetActive(false);
        meshHost.transform.SetParent(xrOrigin.transform, false);
        meshHost.transform.localScale = Vector3.one * 10f;
        meshing.MeshBoundsOrigin = Vector3.zero;
        meshing.MeshBoundsRotation = Quaternion.identity;
        meshing.MeshBoundsScale = meshHost.transform.localScale;
        meshManager = meshHost.AddComponent<ARMeshManager>();
        meshManager.meshPrefab = meshPrefab;
        meshManager.density = 0.5f;
        meshManager.meshesChanged += HideAddedMeshes;
        meshHost.SetActive(true);
    }

    private static void HideAddedMeshes(ARMeshesChangedEventArgs changes)
    {
        foreach (var mesh in changes.added)
        {
            if (mesh != null && mesh.TryGetComponent<MeshRenderer>(out var renderer))
                renderer.enabled = false;
        }
    }

    public Ray GetPointerRay()
    {
        if (controller == null || !controller.IsTracked)
            return default;

        Transform trackingSpace = xrOrigin.CameraFloorOffsetObject.transform;
        Vector3 origin = trackingSpace.TransformPoint(controller.PointerPosition);
        Vector3 direction = trackingSpace.rotation * controller.PointerRotation * Vector3.forward;
        return new Ray(origin, direction);
    }

    public bool IsSceneActionBlockedByUi() =>
        controller == null || !controller.IsTracked ||
        (operationWorkflow != null && operationWorkflow.IsOpen) ||
        IsMenuGrabTargeted() ||
        (uiRayInteractor != null && uiRayInteractor.TryGetCurrentUIRaycastResult(out _)) ||
        (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(-1));

    public bool WasSceneActionRequested()
    {
        bool pressed = triggerPressed;
        triggerPressed = false;
        if (!pressed || controller == null || !controller.IsTracked || IsMenuGrabTargeted())
            return false;

        Ray ray = GetPointerRay();
        if (operationWorkflow != null && operationWorkflow.TryHandlePress(ray))
            return false;
        if (noteDictation != null && noteDictation.TryHandleRecordPress(ray))
            return false;
        if (observationReview != null && observationReview.TryHandleReviewPress(ray))
            return false;
        return markerDetailsPanel == null || !markerDetailsPanel.TryHandleClosePress(ray);
    }

    public bool WasTogglePlacementModeRequested()
    {
        bool pressed = bumperPressed;
        bumperPressed = false;
        return pressed && (operationWorkflow == null || !operationWorkflow.IsOpen);
    }

    private void OnTrigger(InputAction.CallbackContext _) => triggerPressed = true;

    private void OnBumper(InputAction.CallbackContext _) => bumperPressed = true;

    private void OnMenu(InputAction.CallbackContext _)
    {
        if (markerCanvas == null)
            return;

        if (markerCanvas.gameObject.activeSelf)
            markerCanvas.gameObject.SetActive(false);
        else
            ShowMarkerMenu();
    }

    public void ShowMarkerMenu()
    {
        if (markerCanvas == null || markerCanvas.gameObject.activeSelf)
            return;

        positionMenuOnNextFrame = true;
        markerCanvas.gameObject.SetActive(true);
    }

    public bool IsTextInputActive() => false;
    public bool WasSaveRequested() => false;
    public bool WasLoadRequested() => false;
    public bool WasNewSessionRequested() => false;
    public bool WasDeleteSelectedRequested() => false;
    public bool WasExportAnalysisRequested() => false;
    public bool WasAnalyzeWithAiRequested() => false;

    private void OnDestroy()
    {
        if (markerVoiceStarted)
        {
            MLVoice.OnVoiceEvent -= OnMarkerVoice;
            MLVoice.Stop();
        }
        if (markerVoiceConfiguration != null)
            Destroy(markerVoiceConfiguration);

        if (controller != null)
        {
            controller.TriggerPressed -= OnTrigger;
            controller.BumperPressed -= OnBumper;
            controller.MenuPressed -= OnMenu;
        }
        if (meshHost != null)
        {
            meshManager.meshesChanged -= HideAddedMeshes;
            meshManager.DestroyAllMeshes();
            Destroy(meshHost);
        }
        if (addedAnchorManager && anchorManager != null)
            Destroy(anchorManager);
    }
}
