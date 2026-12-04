using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class MarkerDetailsPanel : MonoBehaviour
{
    [SerializeField] private GameObject panelRoot;
    [SerializeField] private TMP_Text markerIdText;
    [SerializeField] private TMP_Text markerTraceText;
    [SerializeField] private TMP_InputField titleInput;
    [SerializeField] private TMP_Dropdown severityDropdown;
    [SerializeField] private TMP_Dropdown statusDropdown;
    [SerializeField] private TMP_InputField rawNoteInput;
    [SerializeField] private GameObject contentRoot;

    [SerializeField] private Button closeButton;

    private PinpointMarkerModel _model;
    public System.Action OnMarkerEdited;
    public System.Action OnCloseRequested;
    public System.Action OnSelectionChanging;
    public TMP_InputField NoteInput => rawNoteInput;
    public PinpointMarkerModel SelectedMarker => _model;
    private void Awake()
    {
        titleInput.onValueChanged.AddListener(OnTitleChanged);
        severityDropdown.onValueChanged.AddListener(OnSeverityChanged);
        statusDropdown.onValueChanged.AddListener(OnStatusChanged);
        rawNoteInput.onValueChanged.AddListener(OnRawNoteChanged);

        Bind(null);
    }

     public void Bind(PinpointMarkerModel data)
    {
        if (_model != data)
            OnSelectionChanging?.Invoke();
        _model = data;
        bool hasSelection = _model != null;

        if (panelRoot != null)
            panelRoot.SetActive(hasSelection);
        if (contentRoot != null)
            contentRoot.SetActive(hasSelection);

        if (!hasSelection) return;

        markerIdText.text = _model.MarkerId;
        RefreshTraceText();
        titleInput.SetTextWithoutNotify(_model.Title);
        severityDropdown.SetValueWithoutNotify((int)_model.Severity);
        statusDropdown.SetValueWithoutNotify((int)_model.Status);
        rawNoteInput.SetTextWithoutNotify(_model.RawNote);
    }

    
    
    public void OnTitleChanged(string value)
    {
        if (_model != null) {
            _model.Title = value;
            RefreshTraceText();
            OnMarkerEdited?.Invoke();
        }
    }

    public void SetSeverityFromVoice(MarkerSeverity severity)
    {
        if (!isActiveAndEnabled || _model == null || _model.Severity == severity)
            return;

        severityDropdown.value = (int)severity;
    }

    private void OnSeverityChanged(int index)
    {
        if (_model != null) {
            _model.Severity = (MarkerSeverity)index;
            RefreshTraceText();
            OnMarkerEdited?.Invoke();
        }
    }

    public void SetStatusFromVoice(MarkerStatus status)
    {
        if (!isActiveAndEnabled || _model == null || _model.Status == status)
            return;

        statusDropdown.value = (int)status;
    }

    private void OnStatusChanged(int index)
    {
        if (_model != null) {
            _model.Status = (MarkerStatus)index;
            RefreshTraceText();
            OnMarkerEdited?.Invoke();
        }
    }

    public void AppendTranscribedNote(string text)
    {
        if (_model == null || string.IsNullOrWhiteSpace(text))
            return;

        string existing = rawNoteInput.text;
        rawNoteInput.text = string.IsNullOrWhiteSpace(existing) ? text : existing.TrimEnd() + "\n" + text;
    }

    private void OnRawNoteChanged(string value)
    {
        if (_model != null) {
            _model.RawNote = value;
            RefreshTraceText();
            OnMarkerEdited?.Invoke();
        }
    }

    public bool TryHandleClosePress(Ray pointerRay)
    {
        if (closeButton == null || !closeButton.isActiveAndEnabled)
            return false;

        var buttonRect = (RectTransform)closeButton.transform;
        var buttonPlane = new Plane(buttonRect.forward, buttonRect.position);
        if (!buttonPlane.Raycast(pointerRay, out float distance))
            return false;

        Vector3 localHit = buttonRect.InverseTransformPoint(pointerRay.GetPoint(distance));
        if (!buttonRect.rect.Contains(new Vector2(localHit.x, localHit.y)))
            return false;

        OnCloseRequested?.Invoke();
        return true;
    }

    public void SetCloseInteractable(bool canClose)
    {
        if (closeButton != null)
            closeButton.interactable = canClose;
    }

    private void RefreshTraceText()
    {
        if (markerTraceText == null || _model == null)
            return;

        markerTraceText.text =
            $"Created: {PinpointTimestamp.FormatDisplay(_model.CreatedAtUtc, "Unknown")}\n" +
            $"Updated: {PinpointTimestamp.FormatDisplay(_model.UpdatedAtUtc, "Unknown")}";
    }
}
