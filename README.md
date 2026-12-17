# Pinpoint

Pinpoint is a Unity prototype for recording spatial observations in shipbuilding and industrial environments. Place a marker, record its title, severity, status, and notes, attach multi-media, voice-to-text then save or export the observations as JSON.  Observations can then be fed into GenAI for feedback, help, instructions, 3D model overlay or agentic execution.

- [Pinpoint_SIM](Assets/Scenes/Pinpoint_SIM.unity) runs in the Unity Editor with mouse and keyboard controls and virtual placement surfaces.
- [Pinpoint_ML](Assets/Scenes/Pinpoint_ML.unity) runs on Magic Leap 2 and uses the controller to place markers on mapped physical surfaces. [MainMenu](Assets/Scenes/MainMenu.unity) opens `Pinpoint_ML`.
- [Pinpoint_MQ](Assets/Scenes/Pinpoint_MQ.unity) placeholder for future Meta Quest implementation.

## Run the simulator

Use Unity 6.3 LTS (`6000.3.10f1`).

Open [Pinpoint_SIM](Assets/Scenes/Pinpoint_SIM.unity). Press **Play** and use the Game view.

The simulator starts in Select mode. Click a marker to select it or click empty space to clear the selection. Switch to Place mode and move the pointer over the virtual ground or cube. A green preview shows a valid placement. Left-click to place a marker and return to Select mode.

| Action | Button | Shortcut |
| --- | --- | --- |
| Switch between marker selection and placement | **Select Marker** / **Place Marker** | `P` |
| Create a new Structured Observation (SO) | **New Observation** | `N` |
| Save the current SO as JSON | **Save Observation** | `S` |
| Reload the last saved SO | **Load Last Observation** | `L` |
| Export SO for GenAI consumption as JSON | **Export Observation** | `E` |
| Remove the selected marker | **Delete Marker** | `Delete` / `Backspace` |

The details panel shows the selected marker's ID, creation and update times, and editable fields. Drag the panel by its handle. A selected sphere turns white. Unselected spheres use their severity color. `Save Observation*` indicates unsaved changes.

### Simulator scene elements

| GameObject | Purpose |
| --- | --- |
| `Main Camera` | Renders the simulator view and provides the camera used to aim with the mouse. |
| `Directional Light` | Lights the virtual scene. |
| `Ground` and `Cube` | Provide visible virtual placement surfaces and colliders for pointer hits. |
| `Pinpoint` | Hosts the marker interaction controls and simulator anchor provider. Its `MousePointerRayProvider` child converts mouse and keyboard input into pointer rays and app actions. |
| `Canvas` | Hosts `SessionToolbar`, which contains the mode and observation controls, and `MarkerDetailsPanel`, which contains the drag handle, marker trace, editable fields, and delete button for markers. |
| `EventSystem` | Routes pointer input to the UI. |

## Run on Magic Leap 2

The project uses the Magic Leap Unity Examples 2.6.0 installation as its base. The current project is configured for Unity 6.3 LTS (`6000.3.10f1`), OpenXR `1.16.1`, and Android x86-64. Unity 6.3 no longer supports creating new projects for Magic Leap 2 and future versions of OpenXR will no longer support Magic Leap 2.  Existing projects are still supported so that is why we base Pinpoint on top of the existing Magic Leap 2 examples project.

1. Open the project in Unity. Use the Android build profile and check that `MainMenu` is first and `Pinpoint_ML` is enabled in the scene list.  This controls which application examples you see under Magic Leap Unity Examples/Main Menu with Pinpoint_ML being at the top.
2. Build and run on Magic Leap 2. Open the installed **Magic Leap Unity Examples** app then choose **Pinpoint_ML** at the top of the examples menu. The examples chooser belongs to `MainMenu` Scene defined in Build Profiles. The 'Exmples' component in the Pinpoint_ML scene hierarchy is disabled and can be used as a template for a Pinpoint sub-menu of modes perhaps.
3. Grant spatial mapping permission if prompted. Start with a stationary table or wall and look around the surface so the headset can map it.
4. `Pinpoint_ML` starts in **Place** mode. Aim the controller at the surface. A sphere previews a valid hit, and the trigger places a marker. Press the bumper to toggle **Place** and **Select**. In **Select** mode, aim at a marker and press the trigger to select it.

Placement requires a hit on the spatial mesh. The mesh is invisible and its colliders remain active. Physical anchors hold markers in place during the current headset session. A black or reflective surface may have gaps in the mesh, so the ray can pass through without showing a placement preview.

## Observation review on Magic Leap 2

The marker form includes a **Review with AI** button below Notes. Fill out the title, severity, status, and notes, then aim at the button and pull the trigger. Finish any active recording or transcription before requesting a review.

The button submits the selected marker to `pinpoint-llm` using `POST /api/v1/observation-reviews`. While waiting, it shows an elapsed timer and blocks duplicate submissions. Requests can take a few minutes on the current home workstation. Existing form fields remain editable while waiting.

Successful feedback is appended beneath the current Notes under an **AI feedback** heading with the service timestamp. The existing notes and edits made while waiting are preserved. Appending feedback marks the observation as unsaved; use **Save Observation** to keep it. The review does not change the marker's severity or status. Failed requests leave notes unchanged and display a short error next to the button. Hiding the form/menu, changing markers, deleting the selected marker, or pausing the application cancels the pending request; canceled feedback is not applied to another marker.

To configure the service, open `Pinpoint_ML`, select **MagicLeapPlatform**, and set **Observation Review Url** on `PinpointHeadsetInput`. The saved default is `http://192.168.86.50:8081/api/v1/observation-reviews`. Use the PC's current LAN address, not `localhost`, because the client runs on the headset. **Observation Review Timeout Seconds** defaults to 360, longer than the service's 300-second provider timeout. Rebuild and deploy after changing these Inspector settings. VTT continues to use the separate **Transcription Url** on port 8080.

Start Ollama and the `pinpoint-llm` Spring Boot application on the PC. The headset must be able to reach TCP port 8081 on that PC; a working Postman request on `localhost` does not test headset network access. This client sends observation fields to the provider-independent Spring API; it contains no model name or direct Ollama calls.

`PinpointObservationReview` creates the button/status row at runtime on the Magic Leap form. The form expands downward to fit the row while retaining its upper edge. The component normalizes Pinpoint's stored 32-character marker ID to the UUID format expected by the API and verifies the returned marker ID before appending feedback. The existing simulator AI-analysis controls are separate from this feature.

### Headset check

1. Start the LLM service, build/deploy `Pinpoint_ML`, place/select a marker, and enter a title and notes.
2. Press **Review with AI**. Check that a timer appears and another trigger press cannot create a duplicate request.
3. Wait for feedback and confirm the original notes remain, the feedback appears below them, and **Save Observation** shows its unsaved indicator. Save and reload to check persistence.
4. Submit another review, then hide the menu or select/delete the marker. Confirm reopening the form does not apply the canceled reply.
5. With the service stopped, request a review. Confirm an error appears and the existing notes remain intact.

### Dictation diagnostics

Dictation shows an elapsed transcription timer. Failure messages distinguish a speech-processing timeout, a busy service, an engine failure, an unavailable service, and a connection failure. The headset log includes recording duration/format, HTTP status, service error detail, and `X-Request-ID` for matching the VTT console. The VTT service logs that request's processing stages and final HTTP status; its default processing timeout is 120 seconds and the headset timeout is 150 seconds.

### Scrolling Notes with the controller

Aim the controller ray inside the Notes text area and slide a finger vertically on the touchpad. Swipe **up** to read farther down the notes and **down** to return toward the beginning. No trigger press or touchpad click is needed. Lift and reposition your finger to continue scrolling. The Notes field keeps its existing height and uses its existing scrollbar and text clipping.

Scrolling does not select text, open the keyboard, edit the notes, or mark the observation as unsaved. It stops when the ray leaves Notes, the menu closes, or controller tracking is lost. Each new touch or selected marker establishes a fresh swipe origin to prevent jumps. Scroll position stays within the text bounds, and short notes do not scroll.

Select **MagicLeapPlatform** in `Pinpoint_ML` and adjust **Notes Scroll Lines Per Swipe** on `PinpointHeadsetInput` to change the speed. The default is approximately 12 lines for a full bottom-to-top swipe; the exact distance depends on the text layout. This uses the existing `Controller/Trackpad` and `Controller/TrackpadTouch` actions; no input bindings need to be added.

## Voice-requested enterprise operations

With a marker selected, say **create inspection report**, **upload inspection report**, or **mail inspection report** (also **email inspection report**). The application sends that operation and the selected marker snapshot to `pinpoint-llm`. A separate, scrollable proposal panel shows the operation, its actual arguments, the source marker fields, and expiry. Nothing executes while a proposal is being prepared or displayed.

The selected marker must have a nonblank Title and Notes. Missing or invalid information opens a warning-colored panel headed **Cannot create report**, **Cannot upload report**, or **Cannot email report**. It identifies the field that needs attention (for example, **Notes are empty**) and provides **Back to marker**. Return to the marker form, type or dictate the missing information, then repeat the voice command. No planning request is sent in this state. **Confirm operation** appears only when a valid proposal is ready for review (or a previously approved operation can be retried). While planning, only **Cancel** is shown; a completed result has **Close**.

Review the proposal, then point at **Confirm operation** and pull the trigger, or say **confirm operation** while the proposal is visible. **Cancel** or **cancel operation** discards an unconfirmed proposal. Aim inside the proposal text and use the touchpad to scroll it. Notes remain unchanged. While the panel is open, the trigger and bumper cannot place/select markers or change placement mode behind it.

The headset sends only the proposal ID and explicit confirmation to `pinpoint-services`. That service retrieves the stored proposal from the LLM service and executes those exact arguments. Repeated confirmation/retries use the same proposal ID. If the execution response is lost, use **Retry approved operation** instead of issuing a new voice request. Closing the menu after confirmation cannot undo an operation; an approved execution may finish in the background. Simulated results are labeled **SIMULATED** and show the returned report, upload, or message IDs.

Create and confirm a report first. Upload/email use the report ID returned for that marker. Email uses a link if the marker's report has an upload ID, otherwise an attachment. Editing marker details after report creation requires creating a new report before upload/email. Report/upload associations are retained in memory while the scene runs; restart/reload requires creating a new report. They are not saved in the marker session JSON.

Start Ollama, `pinpoint-llm` (8081), and `pinpoint-services` (8082). Select **MagicLeapPlatform** in `Pinpoint_ML` to configure **Operation Proposal Url** (default `http://192.168.86.50:8081/api/v1/operation-proposals`) and **Services Base Url** (default `http://192.168.86.50:8082`). The planning timeout reuses **Observation Review Timeout Seconds** (360). The PC firewall must allow headset access to 8081 and 8082.

Planning defaults are configured in `pinpoint-llm`: `OPERATION_TEMPLATE_ID=inspection-standard`, `OPERATION_DESTINATION_ID=inspection-reports`, and `OPERATION_EMAIL_RECIPIENTS=reviewer@example.com`. These are stub test defaults and are shown for review. The model cannot substitute another template/destination or invent recipient addresses. The server keeps unconfirmed proposals for 10 minutes by default. Changing selection, hiding the menu, pausing, or editing marker details cancels an unconfirmed proposal. Dictation and AI review must finish before starting an operation proposal.

### Voice operation headset check

1. Select a marker with a title and notes. Say **create inspection report** and wait for its proposal. Confirm the marker snapshot, report title, and template are displayed; check that no `SIMULATED createInspectionReport` log appears before confirmation.
2. Cancel the proposal and verify no stub ran. Repeat, confirm it, and verify one report ID appears. A repeated **confirm operation** after completion must not create another report.
3. Say **upload inspection report**, review destination and filename, then confirm. Say **mail inspection report**, review recipients/subject/message and link mode, then confirm. Confirm all results are labeled simulated.
4. Request another proposal and close the menu before confirmation. Reopen and verify it cannot execute. Edit the marker and verify upload/email require creating a new report.
5. During an execution-response failure, retry the approved operation and verify it returns the original result rather than executing twice.

## Saved observations

Pinpoint writes both files to Unity's `Application.persistentDataPath`. On Windows, the simulator uses `%USERPROFILE%\AppData\LocalLow\Magic Leap\Magic Leap Unity Examples`.

| File | Contents |
| --- | --- |
| `pinpoint_session.json` | Reloadable session with marker IDs, fields, timestamps, positions, and serialized anchor data. |
| `pinpoint_analysis_export.json` | Structured observations for review, external analysis, persistence and/or GenAI submission. |

Marker IDs are 32-character GUID strings. Creation and update timestamps are stored in ISO 8601 UTC and shown in UTC in the marker details.

## Simulator smoke test

1. Enter Play mode and check that the session starts in Select mode with zero markers.
2. Switch to Place, confirm a green preview on a virtual surface, and click to place a marker. Confirm the simulator returns to Select mode.
3. Select the marker, edit its details, and check that the save button shows an asterisk.
4. Save the session, clear it with **New Observation**, then choose **Load Last Observation**. Check that the marker and its details are restored.
5. Export the observations and open `pinpoint_analysis_export.json` in the app data directory.

## Pinpoint_ML scene hierarchy

These are the top-level objects in `Pinpoint_ML`.

| GameObject | Purpose |
| --- | --- |
| `Directional Light` | Lights rendered content. Its Light component supplies illumination and its URP component holds pipeline-specific settings. |
| `Cube` | Disabled virtual test surface. It has a mesh, renderer, and box collider. Placement currently targets the real-world spatial mesh. |
| `ML Rig` | Supplies the tracked headset camera and controller. The XR Origin defines their reference frame, the input manager enables their actions, and AR Session runs the AR lifecycle. |
| `SceneLauncher` | Disabled example helper that can load a scene from a command-line argument. |
| `Examples` | Disabled instance of the inherited Magic Leap interface. It contains the example navigation, information panels, and controls for moving and locking the menu. |
| `MagicLeapPlatform` | Hosts the Magic Leap controller input and starts spatial mapping and anchoring. |
| `PinpointApp` | Shared prefab containing `MarkerCanvas` and `MarkerInteraction`. |
| `MousePointerRayProvider` | Standalone mouse input object. The headset scene uses `MagicLeapPlatform` for aiming and input. |

The inventories below include each saved child and its attached components, including children inherited from prefabs. `[inactive]` marks an object whose own saved active flag is off. An inactive parent also suppresses its descendants.

### Rig and marker interaction

Under `ML Rig`, `Camera Offset` is the common tracking offset for `Main Camera` and `Controller`. The camera uses the headset pose and provides the audio listener. The controller uses the tracked controller pose and input actions. Its XR ray interactor and line components provide XR interaction and display the aiming ray.

Inside `PinpointApp`, `MarkerCanvas` holds the marker and session UI and `MarkerInteraction` hosts the shared `PinpointSimulatorController`. `SimulatorMarkerAnchorProvider` handles the coordinate data used for saving and loading. The `Pinpoint_ML` scene instance gets its camera from `ML Rig` and its aiming ray, trigger, and bumper from `PinpointHeadsetInput` on `MagicLeapPlatform`.

```text
Directional Light | Transform, Light, UniversalAdditionalLightData
Cube [inactive] | Transform, MeshFilter, MeshRenderer, BoxCollider
ML Rig | Transform, XROrigin, InputActionManager, ARSession
  Camera Offset | Transform
    Main Camera | Transform, Camera, AudioListener, TrackedPoseDriver, UniversalAdditionalCameraData
    Controller | Transform, TrackedPoseDriver, ActionBasedController, XRRayInteractor, LineRenderer, XRInteractorLineVisual, SortingGroup
SceneLauncher [inactive] | Transform, CommandLineSceneLauncher
MagicLeapPlatform | Transform, PinpointHeadsetInput
MousePointerRayProvider | Transform, MousePointerRayProvider
PinpointApp | Transform
  MarkerInteraction | Transform, PinpointSimulatorController, SimulatorMarkerAnchorProvider
```

### MarkerCanvas

- **SessionToolbar** sizes itself around the controls. **SelectModeButton** and **PlaceModeButton** switch interaction modes. **NewButton**, **SaveButton**, **LoadButton**, and **ExportAnalysisButton** manage session data. Each button has a text label. **SessionStatusText** reports session actions.
- **MarkerDetailsPanel** displays and edits the selected marker. **ContentRoot** stacks and sizes the controls. **PanelDragHandle** provides pointer input to the panel's drag controller. **MarkerIdLabel** and **MarkerIdText** identify the marker, and **MarkerTraceText** displays trace information. **TitleInput** and **RawNoteInput** edit text. **SeverityDropdown** and **StatusDropdown** edit the corresponding fields. **DeleteButton** removes the selected marker.
- Each text input has a clipped **Text Area** with a **Placeholder** and a **Text** display. Each dropdown has a current-value **Label**, an **Arrow**, and a hidden **Template** used to build its open list. The template's **Viewport** clips its **Content**, the **Item** toggle uses a background, checkmark, and label, and the **Scrollbar** uses a sliding area and draggable handle.

<details>
<summary>MarkerCanvas children and components</summary>

```text
PinpointApp
  MarkerCanvas | RectTransform, Canvas, CanvasScaler, GraphicRaycaster
    SessionToolbar | RectTransform, ContentSizeFitter
      SelectModeButton | RectTransform, CanvasRenderer, Image, Button
        Text (TMP) | RectTransform, CanvasRenderer, TextMeshProUGUI
      PlaceModeButton | RectTransform, CanvasRenderer, Image, Button
        Text (TMP) | RectTransform, CanvasRenderer, TextMeshProUGUI
      NewButton | RectTransform, CanvasRenderer, Image, Button
        Text (TMP) | RectTransform, CanvasRenderer, TextMeshProUGUI
      SaveButton | RectTransform, CanvasRenderer, Image, Button
        Text (TMP) | RectTransform, CanvasRenderer, TextMeshProUGUI
      LoadButton | RectTransform, CanvasRenderer, Image, Button
        Text (TMP) | RectTransform, CanvasRenderer, TextMeshProUGUI
      ExportAnalysisButton | RectTransform, CanvasRenderer, Image, Button
        Text (TMP) | RectTransform, CanvasRenderer, TextMeshProUGUI
      SessionStatusText | RectTransform, CanvasRenderer, TextMeshProUGUI
    MarkerDetailsPanel | RectTransform, CanvasRenderer, Image, MarkerDetailsPanel, DraggablePanelController
      ContentRoot | RectTransform, VerticalLayoutGroup, ContentSizeFitter
        PanelDragHandle | RectTransform, CanvasRenderer, Image, UIPointerPanelDragInputProvider
        MarkerIdLabel | RectTransform, CanvasRenderer, TextMeshProUGUI
        MarkerIdText | RectTransform, CanvasRenderer, TextMeshProUGUI
        MarkerTraceText | RectTransform, CanvasRenderer, TextMeshProUGUI
        TitleLabel | RectTransform, CanvasRenderer, TextMeshProUGUI
        TitleInput | RectTransform, CanvasRenderer, Image, TMP_InputField
          Text Area | RectTransform, RectMask2D
            Placeholder | RectTransform, CanvasRenderer, TextMeshProUGUI, LayoutElement
            Text | RectTransform, CanvasRenderer, TextMeshProUGUI
        SeverityLabel | RectTransform, CanvasRenderer, TextMeshProUGUI
        SeverityDropdown | RectTransform, CanvasRenderer, Image, TMP_Dropdown
          Label | RectTransform, CanvasRenderer, TextMeshProUGUI
          Arrow | RectTransform, CanvasRenderer, Image
          Template [inactive] | RectTransform, CanvasRenderer, Image, ScrollRect
            Viewport | RectTransform, Mask, CanvasRenderer, Image
              Content | RectTransform
                Item | RectTransform, Toggle
                  Item Background | RectTransform, CanvasRenderer, Image
                  Item Checkmark | RectTransform, CanvasRenderer, Image
                  Item Label | RectTransform, CanvasRenderer, TextMeshProUGUI
            Scrollbar | RectTransform, CanvasRenderer, Image, Scrollbar
              Sliding Area | RectTransform
                Handle | RectTransform, CanvasRenderer, Image
        StatusLabel | RectTransform, CanvasRenderer, TextMeshProUGUI
        StatusDropdown | RectTransform, CanvasRenderer, Image, TMP_Dropdown
          Label | RectTransform, CanvasRenderer, TextMeshProUGUI
          Arrow | RectTransform, CanvasRenderer, Image
          Template [inactive] | RectTransform, CanvasRenderer, Image, ScrollRect
            Viewport | RectTransform, Mask, CanvasRenderer, Image
              Content | RectTransform
                Item | RectTransform, Toggle
                  Item Background | RectTransform, CanvasRenderer, Image
                  Item Checkmark | RectTransform, CanvasRenderer, Image
                  Item Label | RectTransform, CanvasRenderer, TextMeshProUGUI
            Scrollbar | RectTransform, CanvasRenderer, Image, Scrollbar
              Sliding Area | RectTransform
                Handle | RectTransform, CanvasRenderer, Image
        RawNoteLabel | RectTransform, CanvasRenderer, TextMeshProUGUI
        RawNoteInput | RectTransform, CanvasRenderer, Image, TMP_InputField
          Text Area | RectTransform, RectMask2D
            Placeholder | RectTransform, CanvasRenderer, TextMeshProUGUI, LayoutElement
            Text | RectTransform, CanvasRenderer, TextMeshProUGUI
        DeleteButton | RectTransform, CanvasRenderer, Image, Button
          Text (TMP) | RectTransform, CanvasRenderer, TextMeshProUGUI
```

</details>

### Inherited Examples interface

- **Canvas** renders the examples UI and provides pointer raycasting. Its **Raycast Layer** objects provide hit areas. **Workspace** groups the title, top navigation, and detail panels. The title's line, highlight, background, and text draw the header.
- **Detail Panels** organize the left-side Overview, Controls, and Issues containers and the right-side Status and Scenes containers. Each scroll view uses a clipped viewport and a content area. Its controls include a close button, scroll arrows, and a scrollbar. **Button - Open Scene** is the scene-opening control. **Top Menu** groups the tabs for those panels, including text, edges, and hover or pressed visuals.
- **Side Menu** holds the collapse, lock, distance, and quit controls. The buttons use icons and state-specific visuals. **Panel - Information** shows contextual text and **Drag Instructions** describes how to move the interface. **Backside** is the optional rear mesh.
- Across both interfaces, transforms position objects, canvas renderers draw UI geometry, images supply backgrounds and icons, and text components render labels and values. Layout components size or arrange children, masks clip content, and event, button, toggle, and raycaster components handle interaction. The Examples root also has a collider and rigidbody for its grab interaction and a component that positions the panel relative to the camera.

<details>
<summary>Examples children and components</summary>

```text
Examples [inactive] | Transform, UserInterface, XRGrabInteractable, PlaceFromCamera, BoxCollider, Rigidbody
  Canvas | RectTransform, Canvas, CanvasScaler, GraphicRaycaster, CanvasRenderer, TrackedDeviceGraphicRaycaster
    Raycast Layer | RectTransform, CanvasRenderer, Image
    Workspace | RectTransform, CanvasRenderer
      Raycast Layer | RectTransform, CanvasRenderer, Image
      Detail Panels | RectTransform, CanvasRenderer
        Panel - Left | RectTransform, CanvasRenderer, LayoutElement
          Container - Overview | RectTransform, CanvasRenderer
            Line - Horizontal | RectTransform, CanvasRenderer, Image
            Scroll View | RectTransform, CanvasRenderer, Image, ScrollRect, UIScrollView
              Viewport | RectTransform, CanvasRenderer, Image, Mask
                Content | RectTransform, VerticalLayoutGroup, ContentSizeFitter, CanvasRenderer
                  Text - OverviewDescription | RectTransform, CanvasRenderer, Text
              Line - Vertical | RectTransform, CanvasRenderer, Image
              Close Button [inactive] | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                Image - X | RectTransform, CanvasRenderer, Image
              Scrollbar Vertical | RectTransform, CanvasRenderer, Scrollbar
                Line - Horizontal (1) [inactive] | RectTransform, CanvasRenderer, Image
                Line - Horizontal (2) | RectTransform, CanvasRenderer, Image
                Line - Horizontal (3) | RectTransform, CanvasRenderer, Image
                Up | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Up | RectTransform, CanvasRenderer, Image
                Down | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Down | RectTransform, CanvasRenderer, Image
                Sliding Area [inactive] | RectTransform
                  Handle | RectTransform, CanvasRenderer, Image
          Container - Controls [inactive] | RectTransform, CanvasRenderer
            Line - Horizontal [inactive] | RectTransform, CanvasRenderer, Image
            Scroll View | RectTransform, CanvasRenderer, Image, ScrollRect, UIScrollView
              Viewport | RectTransform, CanvasRenderer, Image, Mask
                Content | RectTransform, VerticalLayoutGroup, ContentSizeFitter
                  Text - ControlsDescription | RectTransform, CanvasRenderer, Text
              Line - Vertical | RectTransform, CanvasRenderer, Image
              Close Button [inactive] | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                Image - X | RectTransform, CanvasRenderer, Image
              Scrollbar Vertical | RectTransform, CanvasRenderer, Scrollbar, UIButtonGroup
                Line - Horizontal (1) [inactive] | RectTransform, CanvasRenderer, Image
                Line - Horizontal (2) | RectTransform, CanvasRenderer, Image
                Line - Horizontal (3) | RectTransform, CanvasRenderer, Image
                Up | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Up | RectTransform, CanvasRenderer, Image
                Down | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Down | RectTransform, CanvasRenderer, Image
                Sliding Area [inactive] | RectTransform
                  Handle | RectTransform, CanvasRenderer, Image
          Container - Issues [inactive] | RectTransform, CanvasRenderer
            Line - Horizontal | RectTransform, CanvasRenderer, Image
            Scroll View | RectTransform, CanvasRenderer, Image, ScrollRect, UIScrollView
              Viewport | RectTransform, CanvasRenderer, Image, Mask
                Content | RectTransform, VerticalLayoutGroup, ContentSizeFitter
              Line - Vertical | RectTransform, CanvasRenderer, Image
              Close Button | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                Image - X | RectTransform, CanvasRenderer, Image
              Scrollbar Vertical | RectTransform, CanvasRenderer, Scrollbar, UIButtonGroup
                Line - Horizontal (1) [inactive] | RectTransform, CanvasRenderer, Image
                Line - Horizontal (2) | RectTransform, CanvasRenderer, Image
                Line - Horizontal (3) | RectTransform, CanvasRenderer, Image
                Up | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Up | RectTransform, CanvasRenderer, Image
                Down | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Down | RectTransform, CanvasRenderer, Image
                Sliding Area [inactive] | RectTransform
                  Handle | RectTransform, CanvasRenderer, Image
        Panel - Right | RectTransform, CanvasRenderer, LayoutElement
          Container - Status [inactive] | RectTransform, CanvasRenderer
            Line - Horizontal | RectTransform, CanvasRenderer, Image
            Scroll View | RectTransform, CanvasRenderer, Image, ScrollRect, UIScrollView
              Viewport | RectTransform, CanvasRenderer, Image, Mask
                Content | RectTransform, VerticalLayoutGroup, ContentSizeFitter
                  Text - StatusDescription | RectTransform, CanvasRenderer, Text
              Line - Vertical | RectTransform, CanvasRenderer, Image
              Close Button [inactive] | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                Image - X | RectTransform, CanvasRenderer, Image
              Scrollbar Vertical | RectTransform, CanvasRenderer, Scrollbar
                Line - Horizontal (1) [inactive] | RectTransform, CanvasRenderer, Image
                Line - Horizontal (2) | RectTransform, CanvasRenderer, Image
                Line - Horizontal (3) | RectTransform, CanvasRenderer, Image
                Up | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Up | RectTransform, CanvasRenderer, Image
                Down | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Down | RectTransform, CanvasRenderer, Image
                Sliding Area [inactive] | RectTransform
                  Handle | RectTransform, CanvasRenderer, Image
          Container - Scenes | RectTransform, CanvasRenderer
            Line - Horizontal [inactive] | RectTransform, CanvasRenderer, Image
            Scroll View | RectTransform, CanvasRenderer, Image, ScrollRect, UIScrollView
              Viewport | RectTransform, CanvasRenderer, Image, Mask
                Content | RectTransform, VerticalLayoutGroup, ContentSizeFitter, UIButtonGroup
              Line - Vertical | RectTransform, CanvasRenderer, Image
              Close Button [inactive] | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                Image - X | RectTransform, CanvasRenderer, Image
              Scrollbar Vertical | RectTransform, CanvasRenderer, Scrollbar
                Line - Horizontal (1) [inactive] | RectTransform, CanvasRenderer, Image
                Line - Horizontal (2) | RectTransform, CanvasRenderer, Image
                Line - Horizontal (3) | RectTransform, CanvasRenderer, Image
                Up | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Up | RectTransform, CanvasRenderer, Image
                Down | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
                  Image - Hover [inactive] | RectTransform, CanvasRenderer, Image
                  Image - Arrow Down | RectTransform, CanvasRenderer, Image
                Sliding Area [inactive] | RectTransform
                  Handle | RectTransform, CanvasRenderer, Image
            Button - Open Scene [inactive] | RectTransform, CanvasRenderer, Image, LayoutElement, EventTrigger, UIButton
              Text - Open Scene | RectTransform, CanvasRenderer, Text, Shadow
      Top Menu | RectTransform, CanvasRenderer
        Background | RectTransform, CanvasRenderer, Image
        Left | RectTransform, CanvasRenderer, HorizontalLayoutGroup, UIButtonGroup
          Image - Overview | RectTransform, CanvasRenderer, Image, LayoutElement, EventTrigger, UIButton
            Image - Hover | RectTransform, CanvasRenderer, Image
            Image - Edge | RectTransform, CanvasRenderer, Image
            Text - Overview | RectTransform, CanvasRenderer, Text, Shadow
          Image - Controls [inactive] | RectTransform, CanvasRenderer, Image, LayoutElement, EventTrigger, UIButton
            Image - Hover | RectTransform, CanvasRenderer, Image
            Image - Press | RectTransform, CanvasRenderer, Image
            Image - Edge | RectTransform, CanvasRenderer, Image
            Text - Controls | RectTransform, CanvasRenderer, Text, Shadow
          Image - Issues [inactive] | RectTransform, CanvasRenderer, Image, LayoutElement, EventTrigger, UIButton
            Text - Issues | RectTransform, CanvasRenderer, Text, Shadow
            Image - Hover | RectTransform, CanvasRenderer, Image
            Image - Edge | RectTransform, CanvasRenderer, Image
        Right | RectTransform, CanvasRenderer, HorizontalLayoutGroup, UIButtonGroup
          Image - Status [inactive] | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton, LayoutElement
            Image - Edge | RectTransform, CanvasRenderer, Image
            Image - Hover | RectTransform, CanvasRenderer, Image
            Text - Status | RectTransform, CanvasRenderer, Text, Shadow
          Image - Scenes | RectTransform, CanvasRenderer, Image, EventTrigger, UIButton
            Image - Hover | RectTransform, CanvasRenderer, Image
            Image - Edge | RectTransform, CanvasRenderer, Image
            Text - Scenes | RectTransform, CanvasRenderer, Text, Shadow
      Title | RectTransform, CanvasRenderer
        Line | RectTransform, CanvasRenderer, Image
          Highlight | RectTransform, CanvasRenderer, Image
        Background | RectTransform, CanvasRenderer, Image
        Text - Title | RectTransform, CanvasRenderer, Text, Shadow
    Side Menu | RectTransform, VerticalLayoutGroup
      Menu - View Mode [inactive] | RectTransform, CanvasRenderer
        Button - Collapse | RectTransform, CanvasRenderer, Image, EventTrigger, UIToggleButton
          Image - Background [inactive] | RectTransform, CanvasRenderer, Image
          Image - Edge | RectTransform, CanvasRenderer, Image
          Icon - Default | RectTransform, CanvasRenderer, Image
          Icon - Active [inactive] | RectTransform, CanvasRenderer, Image
        Panel - Information | RectTransform
          Image - Background | RectTransform, CanvasRenderer, Image
          Image - Edge | RectTransform, CanvasRenderer, Image
          Text | RectTransform, CanvasRenderer, Text, Shadow
      Menu - Lock [inactive] | RectTransform, CanvasRenderer
        Button - Lock | RectTransform, CanvasRenderer, Image, EventTrigger, UIToggleButton
          Image - Background [inactive] | RectTransform, CanvasRenderer, Image
          Image - Edge | RectTransform, CanvasRenderer, Image
          Icon - Default | RectTransform, CanvasRenderer, Image
          Icon - Active [inactive] | RectTransform, CanvasRenderer, Image
        Panel - Information | RectTransform
          Image - Background | RectTransform, CanvasRenderer, Image
          Image - Edge | RectTransform, CanvasRenderer, Image
          Text | RectTransform, CanvasRenderer, Text, Shadow
      Menu - Distance [inactive] | RectTransform, CanvasRenderer
        Button - Distance | RectTransform, CanvasRenderer, Image, EventTrigger, UIToggleButton
          Image - Background | RectTransform, CanvasRenderer, Image
          Image - Edge | RectTransform, CanvasRenderer, Image
          Icon - Default | RectTransform, CanvasRenderer
            Icon - Pin | RectTransform, CanvasRenderer, Image
            Icon - Arrow Up | RectTransform, CanvasRenderer, Image
            Icon - Arrow Down | RectTransform, CanvasRenderer, Image
          Icon - Active [inactive] | RectTransform, CanvasRenderer
            Icon - Pin | RectTransform, CanvasRenderer, Image
            Icon - Arrow Up | RectTransform, CanvasRenderer, Image
            Icon - Arrow Down | RectTransform, CanvasRenderer, Image
          Icon - Disabled [inactive] | RectTransform, CanvasRenderer
            Icon - Pin | RectTransform, CanvasRenderer, Image
            Icon - Arrow Up | RectTransform, CanvasRenderer, Image
            Icon - Arrow Down | RectTransform, CanvasRenderer, Image
        Panel - Information | RectTransform
          Image - Background | RectTransform, CanvasRenderer, Image
          Image - Edge | RectTransform, CanvasRenderer, Image
          Text | RectTransform, CanvasRenderer, Text, Shadow
      Menu - Quit | RectTransform, CanvasRenderer
        Button - Quit | RectTransform, CanvasRenderer, Image, EventTrigger, UIToggleButton
          Image - Background | RectTransform, CanvasRenderer, Image
          Image - Edge | RectTransform, CanvasRenderer, Image
          Icon - Default | RectTransform, CanvasRenderer, Image
        Panel - Information | RectTransform
          Image - Background | RectTransform, CanvasRenderer, Image
          Image - Edge | RectTransform, CanvasRenderer, Image
          Text | RectTransform, CanvasRenderer, Text, Shadow
      Drag Instructions | RectTransform, CanvasGroup
        Image - Background | RectTransform, CanvasRenderer, Image
        Image - Edge | RectTransform, CanvasRenderer, Image
        Text | RectTransform, CanvasRenderer, Text, Shadow
    Backside [inactive] | Transform, MeshFilter, MeshRenderer
```

</details>

### Objects created at runtime

| Object or component | Purpose |
| --- | --- |
| `Pinpoint Spatial Mesh` | Hosts the `ARMeshManager`. Spatial mesh chunks use mesh filters and colliders, with their mesh renderers disabled. |
| `ARAnchorManager` | Added to the XR origin if needed to manage session anchors. |
| `PlacementPreview` | Shows a temporary sphere at the current valid hit. It does not participate in marker selection or surface collision. |
| `Marker` | Instantiated from the [marker prefab](Assets/Pinpoint/Prefabs/Marker.prefab). Its mesh filter and renderer draw the sphere, its sphere collider makes it selectable, and `PinpointMarkerView` controls the display. The marker model stores the observation. A newly placed marker gets an `ARAnchor` when anchoring is available. The rectangular status badge is disabled. |
