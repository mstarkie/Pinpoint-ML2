using System.Collections;
using MagicLeap.Android;
using MagicLeap.Examples;
using MagicLeap.OpenXR.Features.Meshing;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.OpenXR;
/**
    Reads the Magic Leap controller’s pointing pose and converts it to Unity world coordinates. It routes the 
    trigger to the existing scene action and the bumper to the existing Place/Select toggle. It also 
    requests spatial mapping permission and starts an ARMeshManager with the Meshing example’s collider prefab.
*/
public sealed class PinpointHeadsetInput : MonoBehaviour, IPointerRayProvider, IPinpointInteractionInputProvider
{
    [SerializeField] private Camera headsetCamera;
    [SerializeField] private MeshFilter meshPrefab;

    private MagicLeapController controller;
    private XROrigin xrOrigin;
    private GameObject meshHost;
    private ARMeshManager meshManager;
    private ARAnchorManager anchorManager;
    private bool addedAnchorManager;
    private bool triggerPressed;
    private bool bumperPressed;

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

        controller = MagicLeapController.Instance;
        controller.TriggerPressed += OnTrigger;
        controller.BumperPressed += OnBumper;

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
        (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(-1));

    public bool WasSceneActionRequested()
    {
        bool pressed = triggerPressed;
        triggerPressed = false;
        return pressed && controller != null && controller.IsTracked;
    }

    public bool WasTogglePlacementModeRequested()
    {
        bool pressed = bumperPressed;
        bumperPressed = false;
        return pressed && !IsSceneActionBlockedByUi();
    }

    private void OnTrigger(InputAction.CallbackContext _) => triggerPressed = true;
    private void OnBumper(InputAction.CallbackContext _) => bumperPressed = true;

    public bool IsTextInputActive() => false;
    public bool WasSaveRequested() => false;
    public bool WasLoadRequested() => false;
    public bool WasNewSessionRequested() => false;
    public bool WasDeleteSelectedRequested() => false;
    public bool WasExportAnalysisRequested() => false;
    public bool WasAnalyzeWithAiRequested() => false;

    private void OnDestroy()
    {
        if (controller != null)
        {
            controller.TriggerPressed -= OnTrigger;
            controller.BumperPressed -= OnBumper;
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
