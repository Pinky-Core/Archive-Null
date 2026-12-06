using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using ArchiveNull.Evidence;
using ArchiveNull.Narrative;
#if UNITY_EDITOR
using UnityEditor;
#endif

public class InspectObject : MonoBehaviour
{
    [Header("Interaction animation")]
    [Min(0.05f)] public float inspectTransitionDuration = 0.28f;
    private bool transitioning;
    private bool movementPreviouslyEnabled;
    private bool lookPreviouslyEnabled;
    public float interactionDistance = 1f;
    public Transform inspectPosition;
    public Transform player;
    public FirstPersonMovement movementScript;
    public FirstPersonLook lookScript;
    public Text inspectText;
    public float rotationSpeed = 300f;
    public float zoomSpeed = 0.35f;
    public float minInspectDistance = 0.35f;
    public float maxInspectDistance = 1.25f;
    public float cameraClipPadding = 0.12f;
    public float holdRadius = 0.18f;
    public float obstructionPadding = 0.03f;
    public LayerMask obstructionLayers = ~0;
    public bool avoidObstructionsWhileInspecting;
    public bool disableObjectCollisionWhileInspecting = true;
    public bool climbToVisualRoot = true;

    [Header("Reticle")]
    public bool createReticleIfMissing = true;
    public Color reticleIdleColor = new Color(0.8f, 0.92f, 0.94f, 0.5f);
    public Color reticleInteractColor = new Color(0.15f, 1f, 0.92f, 1f);

    private Camera playerCamera;
    private GameObject currentObject = null;
    private bool isInspecting = false;
    private Vector3 originalPosition;
    private Vector3 originalLocalScale;
    private Quaternion originalRotation;
    private Transform originalParent;
    private int originalSiblingIndex;
    private Vector3 originalInspectLocalPosition;
    private Quaternion originalInspectLocalRotation;
    private bool originalKinematic;
    private Collider[] inspectedColliders;
    private bool[] inspectedColliderStates;
    private Rigidbody playerRigidbody;
    private Rigidbody inspectedRigidbody;
    private RigidbodyConstraints originalConstraints;
    private float inspectDistance;
    private float inspectAnchorDistance;
    private float heldCollisionRadius;
    private Vector3 heldLocalCenterOffset;
    private readonly RaycastHit[] obstructionHits = new RaycastHit[16];
    private CanvasGroup reticleGroup;
    private RectTransform reticleRoot;
    private Image reticleDot;
    private Image reticleRing;

    public static bool IsAnyInspecting { get; private set; }

    void Awake()
    {
        // En escenas antiguas este componente quedo copiado en cada objeto inspeccionable.
        // Solo el componente colocado en el punto de inspeccion debe procesar input.
        bool isInspectionController = inspectPosition != null && gameObject == inspectPosition.gameObject;
        if (!isInspectionController)
        {
            enabled = false;
            return;
        }

        SpriteRenderer marker = GetComponent<SpriteRenderer>();
        if (marker != null)
        {
            marker.enabled = false;
        }
    }

    void Start()
    {
        if (!enabled)
        {
            return;
        }

        playerCamera = inspectPosition != null ? inspectPosition.GetComponentInParent<Camera>() : null;
        if (playerCamera == null)
        {
            playerCamera = Camera.main;
        }
        playerRigidbody = player != null ? player.GetComponent<Rigidbody>() : null;
        if (playerRigidbody != null)
        {
            originalConstraints = playerRigidbody.constraints;
        }
        if (inspectText != null)
        {
            inspectText.gameObject.SetActive(false);
        }

        if (createReticleIfMissing)
        {
            CreateReticle();
        }
    }

    void Update()
    {
        if(EchoMemory.BlocksInput || SalasComputer.BlocksInput) return;
        if(ArchiveNull.Evidence.EvidenceMarkerPlacement.HandledInputThisFrame) return;
        if (ArchiveNull.Evidence.TestingToolsController.IsPlacing || ArchiveNull.Evidence.TestingToolsController.BrushActive) return;
        if (GlobalPauseMenu.IsPaused || RuntimeConfirmationDialog.IsOpen || EvidenceNotebookUI.IsAnyNotebookOpen ||
            ArchiveNull.Accusation.AccusationPanel.IsAnyOpen || Keypad.IsAnyOpen) return;
        if (transitioning) return;
        if (PhoneEvidenceReader.IsAnyOpen && !isInspecting)
        {
            SetReticleState(false, false);
            if (inspectText != null) inspectText.gameObject.SetActive(false);
            return;
        }

        if (isInspecting)
        {
            if (GlobalPauseMenu.IsPaused)
            {
                return;
            }

            UpdateHeldObjectPosition();

            if (GlobalInputBindings.WasPressed(GameInputAction.ReleaseInspect))
            {
                ReleaseObject();
                return;
            }

            if (currentObject != null && Mouse.current != null && Mouse.current.leftButton.isPressed)
            {
                RotateObject();
            }

            UpdateZoom();
        }
        else
        {
            if (EvidenceCameraController.IsAnyCameraModeActive)
            {
                SetReticleState(false, false);
                if (inspectText != null)
                {
                    inspectText.gameObject.SetActive(false);
                }

                return;
            }

            Vector2 mousePosition = Mouse.current != null ? Mouse.current.position.ReadValue() : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            if (playerCamera == null) return;
            Ray ray = playerCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var tools=playerCamera.GetComponentInParent<ArchiveNull.Evidence.TestingToolsController>();
            if(tools!=null && ArchiveNull.Evidence.PlacementSurface.Raycast(ray,3*ArchiveNull.Evidence.TestingToolsController.PlayerScale(tools.transform,playerCamera.transform),tools.transform,out RaycastHit toolHit))
            {
                var marker=toolHit.collider.GetComponentInParent<ArchiveNull.Evidence.EvidenceMarker>();
                if(marker!=null || tools.OwnsTripod(toolHit.collider))
                {
                    SetReticleState(true,true);
                    if(inspectText!=null) { inspectText.gameObject.SetActive(true); inspectText.text="("+GlobalInputBindings.GetDisplayName(GameInputAction.Interact)+") "+(marker!=null ? "Recoger marcador "+marker.Number : "Montar / recuperar herramienta"); }
                    return;
                }
            }
            if (Physics.Raycast(ray, out RaycastHit hit, interactionDistance))
            {
                GameObject inspectableObject = ResolveInspectableObject(hit.collider);
                if (inspectableObject != null)
                {
                    SetReticleState(true, true);
                    if (inspectText != null)
                    {
                        inspectText.gameObject.SetActive(true);
                        inspectText.text = "(" + GlobalInputBindings.GetDisplayName(GameInputAction.Inspect) + ") " + GameLocalization.Text("Inspeccionar", "Inspect");
                    }

                    if (GlobalInputBindings.WasPressed(GameInputAction.Inspect))
                    {
                        TryPickObject(inspectableObject);
                    }
                }
                else
                {
                    SetReticleState(true, false);
                    if (inspectText != null)
                    {
                        inspectText.gameObject.SetActive(false);
                    }
                }
            }
            else
            {
                SetReticleState(true, false);
                if (inspectText != null)
                {
                    inspectText.gameObject.SetActive(false);
                }
            }
        }
    }

    void TryPickObject(GameObject obj)
    {
        if (obj == null || playerCamera == null || inspectPosition == null)
        {
            Debug.LogWarning("[InspectObject] No se puede inspeccionar: falta objeto, camara principal o inspectPosition.", this);
            return;
        }

        currentObject = obj;
#if UNITY_EDITOR
        if (GameObjectUtility.AreStaticEditorFlagsSet(currentObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI))
        {
            Debug.LogWarning($"[InspectObject] '{currentObject.name}' esta marcado Static. Para inspeccionarlo bien, desactiva Batching Static/Contribute GI en ese objeto o usa un prefab no static.", currentObject);
        }
#endif
        originalPosition = currentObject.transform.position;
        originalLocalScale = currentObject.transform.localScale;
        originalRotation = currentObject.transform.rotation;
        originalParent = currentObject.transform.parent;
        originalSiblingIndex = currentObject.transform.GetSiblingIndex();
        originalInspectLocalPosition = inspectPosition.localPosition;
        originalInspectLocalRotation = inspectPosition.localRotation;
        inspectedRigidbody = currentObject.GetComponent<Rigidbody>();
        if (inspectedRigidbody != null)
        {
            originalKinematic = inspectedRigidbody.isKinematic;
            if (!inspectedRigidbody.isKinematic)
            {
                inspectedRigidbody.linearVelocity = Vector3.zero;
                inspectedRigidbody.angularVelocity = Vector3.zero;
            }
            inspectedRigidbody.isKinematic = true;
        }

        CacheAndDisableInspectedColliders();
        var foreground=GetComponent<InspectionForeground>() ?? gameObject.AddComponent<InspectionForeground>();
        foreground.Begin(playerCamera,currentObject.transform);
        inspectAnchorDistance = Vector3.Distance(playerCamera.transform.position, inspectPosition.position);
        inspectDistance = Mathf.Clamp(inspectAnchorDistance, GetMinimumSafeInspectDistance(), Mathf.Max(maxInspectDistance, inspectAnchorDistance));
        currentObject.transform.SetParent(inspectPosition, true);
        ShowInspectionNarration(currentObject);
        var echoTarget=currentObject.GetComponent<EvidenceTarget>();
        string echoId=echoTarget!=null ? echoTarget.EvidenceData.evidenceId : "";
        GameTelemetry.Record("inspection_started",string.IsNullOrEmpty(echoId) ? currentObject.name:echoId);
        if(echoId is "f1_house_cup" or "f1_house_cube")
        {
            var echo=GetComponent<EchoMemory>() ?? gameObject.AddComponent<EchoMemory>();
            bool cup=echoId=="f1_house_cup";
            echo.Play(originalPosition,cup ? "echo_cup":"echo_note",cup ? "El té estaba caliente. Escuché pasos en el lateral. Después, me costaba mantener los ojos abiertos.":"Anoté lo de la firma y los comprobantes. Mañana voy a llamar a Funes. Si no respondo, que avisen a Sofía.");
        }
        isInspecting = true;
        IsAnyInspecting = true;
        movementPreviouslyEnabled = movementScript != null && movementScript.enabled;
        lookPreviouslyEnabled = lookScript != null && lookScript.enabled;
        if (movementScript != null) movementScript.enabled = false;
        if (lookScript != null) lookScript.enabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (playerRigidbody != null) playerRigidbody.constraints = RigidbodyConstraints.FreezeAll;
        SetReticleState(false, false);
        StartCoroutine(AnimateInspection(false));
        if (inspectText != null)
        {
            inspectText.gameObject.SetActive(false);
        }
    }

    private static void ShowInspectionNarration(GameObject inspectedObject)
    {
        if (inspectedObject == null || EvidenceGuidanceController.ExistingInstance == null)
        {
            return;
        }

        InspectableNarration custom = inspectedObject.GetComponent<InspectableNarration>() ??
                                       inspectedObject.GetComponentInParent<InspectableNarration>() ??
                                       inspectedObject.GetComponentInChildren<InspectableNarration>(true);
        if (custom != null && !string.IsNullOrWhiteSpace(custom.GetText()))
        {
            EvidenceGuidanceController.ExistingInstance.ShowInspectionSubtitle(custom.GetText());
            return;
        }

        EvidenceTarget evidence = inspectedObject.GetComponent<EvidenceTarget>() ??
                                  inspectedObject.GetComponentInParent<EvidenceTarget>() ??
                                  inspectedObject.GetComponentInChildren<EvidenceTarget>(true);
        if (evidence != null && evidence.EvidenceData != null)
        {
            EvidenceData data = evidence.EvidenceData;
            string narrativeLine = EvidenceTextLocalization.Narrative(data);
            if (!string.IsNullOrWhiteSpace(narrativeLine))
            {
                EvidenceGuidanceController.ExistingInstance.ShowInspectionSubtitle(narrativeLine);
            }
            return;
        }

        string readableName = EvidenceTextLocalization.ReadableObjectName(inspectedObject.name);
        if (string.IsNullOrWhiteSpace(readableName) || readableName.StartsWith("Cube", System.StringComparison.OrdinalIgnoreCase))
        {
            readableName = GameLocalization.Text("un objeto sin identificar", "an unidentified object");
        }

        EvidenceGuidanceController.ExistingInstance.ShowInspectionSubtitle(
            GameLocalization.Text("Esto parece ser ", "This appears to be ") + readableName.ToLowerInvariant() + ".");
    }

    GameObject ResolveInspectableObject(Collider hitCollider)
    {
        if (hitCollider == null)
        {
            return null;
        }

        Transform candidate = hitCollider.transform;
        Transform tagged = null;
        while (candidate != null)
        {
            if (player != null && candidate == player)
            {
                break;
            }

            if (candidate.CompareTag("Inspectable"))
            {
                tagged = candidate;
                break;
            }

            candidate = candidate.parent;
        }

        if (tagged == null)
        {
            return null;
        }

        if (!climbToVisualRoot || HasEnabledRenderer(tagged))
        {
            return tagged.gameObject;
        }

        Transform visualRoot = tagged;
        Transform parent = tagged.parent;
        while (parent != null)
        {
            if (player != null && parent == player)
            {
                break;
            }

            if (HasEnabledRenderer(parent))
            {
                visualRoot = parent;
                break;
            }

            parent = parent.parent;
        }

        return visualRoot.gameObject;
    }

    static bool HasEnabledRenderer(Transform root)
    {
        if (root == null)
        {
            return false;
        }

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].enabled)
            {
                return true;
            }
        }

        return false;
    }

    void ReleaseObject()
    {
        if (!transitioning && currentObject != null) StartCoroutine(AnimateInspection(true));
    }

    private System.Collections.IEnumerator AnimateInspection(bool returning)
    {
        transitioning = true;
        Vector3 from = currentObject.transform.position;
        Quaternion rotation = currentObject.transform.rotation;
        float elapsed = 0f;
        while (elapsed < inspectTransitionDuration && currentObject != null)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, elapsed / Mathf.Max(0.05f, inspectTransitionDuration));
            currentObject.transform.position = Vector3.Lerp(from, returning ? originalPosition : GetSafeInspectObjectPosition(), t);
            currentObject.transform.rotation = Quaternion.Slerp(rotation, returning ? originalRotation : inspectPosition.rotation, t);
            yield return null;
        }
        transitioning = false;
        if (returning || currentObject == null) RestoreObject();
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        transitioning = false;
        if (isInspecting) RestoreObject();
    }

    void RestoreObject()
    {
        if(isInspecting) GameTelemetry.Record("inspection_ended");
        if (currentObject == null)
        {
            isInspecting = false;
            IsAnyInspecting = false;
            if (movementScript != null) movementScript.enabled = movementPreviouslyEnabled;
            if (lookScript != null) lookScript.enabled = lookPreviouslyEnabled;
            return;
        }
        if (currentObject != null)
        {
            if (inspectedRigidbody != null)
            {
                inspectedRigidbody.isKinematic = originalKinematic;
            }

            RestoreInspectedColliders();
            currentObject.transform.SetParent(originalParent, true);
            if (originalParent != null)
            {
                currentObject.transform.SetSiblingIndex(Mathf.Clamp(originalSiblingIndex, 0, originalParent.childCount - 1));
            }
            currentObject.transform.position = originalPosition;
            currentObject.transform.rotation = originalRotation;
            currentObject.transform.localScale = originalLocalScale;
            inspectPosition.localPosition = originalInspectLocalPosition;
            inspectPosition.localRotation = originalInspectLocalRotation;
            currentObject = null;
            inspectedRigidbody = null;
            isInspecting = false;
            IsAnyInspecting = false;
            if (movementScript != null) movementScript.enabled = movementPreviouslyEnabled;
            if (lookScript != null) lookScript.enabled = lookPreviouslyEnabled;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            if (playerRigidbody != null) playerRigidbody.constraints = originalConstraints;
            SetReticleState(true, false);
        }
    }

    void RotateObject()
    {
        if (currentObject == null || playerCamera == null)
        {
            return;
        }

        Vector2 mouseDelta = Mouse.current != null ? Mouse.current.delta.ReadValue() : Vector2.zero;
        float rotateX = mouseDelta.x * rotationSpeed * Time.deltaTime * 0.1f;
        float rotateY = mouseDelta.y * rotationSpeed * Time.deltaTime * 0.1f;

        inspectPosition.Rotate(playerCamera.transform.up, -rotateX, Space.World);
        inspectPosition.Rotate(playerCamera.transform.right, rotateY, Space.World);
        UpdateHeldObjectPosition();
    }

    void UpdateZoom()
    {
        if (Mouse.current == null || currentObject == null)
        {
            return;
        }

        float scroll = Mouse.current.scroll.ReadValue().y;
        if (Mathf.Abs(scroll) <= 0.001f)
        {
            return;
        }

        float maximumDistance = Mathf.Max(maxInspectDistance, inspectAnchorDistance, GetMinimumSafeInspectDistance());
        inspectDistance = Mathf.Clamp(inspectDistance - scroll * zoomSpeed * 0.01f, GetMinimumSafeInspectDistance(), maximumDistance);
        Vector3 localDirection = originalInspectLocalPosition.sqrMagnitude > 0.0001f
            ? originalInspectLocalPosition.normalized
            : Vector3.forward;
        inspectPosition.localPosition = localDirection * inspectDistance;
        UpdateHeldObjectPosition();
    }

    void UpdateHeldObjectPosition()
    {
        if (currentObject == null)
        {
            return;
        }

        currentObject.transform.position = GetSafeInspectObjectPosition();
    }

    Vector3 GetSafeInspectObjectPosition()
    {
        Vector3 desiredCenter = GetSafeInspectCenterPosition();
        return desiredCenter - currentObject.transform.rotation * heldLocalCenterOffset;
    }

    Vector3 GetSafeInspectCenterPosition()
    {
        Vector3 origin = playerCamera.transform.position;
        Vector3 anchorOffset = inspectPosition.position - origin;
        Vector3 direction = anchorOffset.sqrMagnitude > 0.0001f ? anchorOffset.normalized : playerCamera.transform.forward;
        float maximumDistance = Mathf.Max(maxInspectDistance, inspectAnchorDistance);
        float distance = Mathf.Clamp(inspectDistance, GetMinimumSafeInspectDistance(), maximumDistance);
        if (!avoidObstructionsWhileInspecting)
        {
            return origin + direction * distance;
        }

        float radius = Mathf.Max(holdRadius, heldCollisionRadius);
        int hitCount = Physics.SphereCastNonAlloc(origin, radius, direction, obstructionHits, distance, obstructionLayers, QueryTriggerInteraction.Ignore);
        float nearestDistance = distance;
        bool obstructed = false;
        for (int i = 0; i < hitCount; i++)
        {
            Collider hitCollider = obstructionHits[i].collider;
            if (hitCollider == null || IsIgnoredObstruction(hitCollider))
            {
                continue;
            }

            nearestDistance = Mathf.Min(nearestDistance, obstructionHits[i].distance);
            obstructed = true;
        }

        float safeDistance = obstructed ? nearestDistance - obstructionPadding : nearestDistance;
        return origin + direction * Mathf.Max(0.02f, safeDistance);
    }

    float GetMinimumSafeInspectDistance()
    {
        float cameraNear = playerCamera != null ? playerCamera.nearClipPlane : 0.03f;
        float objectRadius = avoidObstructionsWhileInspecting ? heldCollisionRadius : holdRadius;
        return Mathf.Max(minInspectDistance, cameraNear + objectRadius + cameraClipPadding);
    }

    void CacheAndDisableInspectedColliders()
    {
        inspectedColliders = currentObject.GetComponentsInChildren<Collider>(true);
        inspectedColliderStates = new bool[inspectedColliders.Length];
        Bounds combinedBounds = default;
        bool hasBounds = false;
        Bounds visualBounds = default;
        bool hasVisualBounds = false;
        Renderer[] renderers = currentObject.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer renderer = renderers[i];
            if (renderer == null || !renderer.enabled)
            {
                continue;
            }

            if (!hasVisualBounds)
            {
                visualBounds = renderer.bounds;
                hasVisualBounds = true;
            }
            else
            {
                visualBounds.Encapsulate(renderer.bounds);
            }
        }

        for (int i = 0; i < inspectedColliders.Length; i++)
        {
            inspectedColliderStates[i] = inspectedColliders[i] != null && inspectedColliders[i].enabled;
            if (inspectedColliders[i] != null && inspectedColliderStates[i])
            {
                if (!hasBounds)
                {
                    combinedBounds = inspectedColliders[i].bounds;
                    hasBounds = true;
                }
                else
                {
                    combinedBounds.Encapsulate(inspectedColliders[i].bounds);
                }
            }

            if (disableObjectCollisionWhileInspecting && inspectedColliders[i] != null)
            {
                inspectedColliders[i].enabled = false;
            }
        }

        if (hasBounds)
        {
            heldCollisionRadius = Mathf.Max(combinedBounds.extents.x, combinedBounds.extents.y, combinedBounds.extents.z);
        }
        else if (hasVisualBounds)
        {
            heldCollisionRadius = Mathf.Max(visualBounds.extents.x, visualBounds.extents.y, visualBounds.extents.z);
        }
        else
        {
            heldCollisionRadius = holdRadius;
        }

        Bounds centerBounds = hasVisualBounds ? visualBounds : combinedBounds;
        heldLocalCenterOffset = (hasVisualBounds || hasBounds) ? currentObject.transform.InverseTransformPoint(centerBounds.center) : Vector3.zero;
    }

    void RestoreInspectedColliders()
    {
        GetComponent<InspectionForeground>()?.End();
        if (inspectedColliders == null || inspectedColliderStates == null)
        {
            return;
        }

        for (int i = 0; i < inspectedColliders.Length; i++)
        {
            if (inspectedColliders[i] != null)
            {
                inspectedColliders[i].enabled = i < inspectedColliderStates.Length && inspectedColliderStates[i];
            }
        }

        inspectedColliders = null;
        inspectedColliderStates = null;
        heldCollisionRadius = 0f;
        heldLocalCenterOffset = Vector3.zero;
    }

    bool IsIgnoredObstruction(Collider candidate)
    {
        if (candidate == null)
        {
            return true;
        }

        if (currentObject != null && candidate.transform.IsChildOf(currentObject.transform))
        {
            return true;
        }

        return player != null && candidate.transform.IsChildOf(player);
    }

    void CreateReticle()
    {
        if (reticleGroup != null)
        {
            return;
        }

        GameObject canvasObject = new GameObject("InspectReticleCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 700;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject root = new GameObject("Reticle", typeof(RectTransform), typeof(CanvasGroup));
        root.transform.SetParent(canvasObject.transform, false);
        reticleRoot = root.GetComponent<RectTransform>();
        reticleRoot.anchorMin = new Vector2(0.5f, 0.5f);
        reticleRoot.anchorMax = new Vector2(0.5f, 0.5f);
        reticleRoot.pivot = new Vector2(0.5f, 0.5f);
        reticleRoot.sizeDelta = new Vector2(28f, 28f);
        reticleGroup = root.GetComponent<CanvasGroup>();
        reticleGroup.interactable = false;
        reticleGroup.blocksRaycasts = false;

        reticleRing = CreateReticleImage("Ring", reticleRoot);
        reticleRing.rectTransform.sizeDelta = new Vector2(18f, 18f);
        reticleRing.sprite = CreateRingSprite(64);

        reticleDot = CreateReticleImage("Dot", reticleRoot);
        reticleDot.rectTransform.sizeDelta = new Vector2(4f, 4f);
        reticleDot.sprite = CreateDotSprite(32);

        SetReticleState(true, false);
    }

    Image CreateReticleImage(string name, RectTransform parent)
    {
        GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.raycastTarget = false;
        RectTransform rect = image.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        return image;
    }

    void SetReticleState(bool visible, bool interactable)
    {
        if (reticleGroup == null)
        {
            return;
        }

        reticleGroup.alpha = visible ? 1f : 0f;
        Color color = interactable ? reticleInteractColor : reticleIdleColor;
        if (reticleDot != null) reticleDot.color = color;
        if (reticleRing != null) reticleRing.color = color;
        if (reticleRoot != null) reticleRoot.localScale = Vector3.one * (interactable ? 1.28f : 1f);
    }

    static Sprite CreateDotSprite(int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        float radius = size * 0.46f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float alpha = Mathf.Clamp01((radius - Vector2.Distance(new Vector2(x, y), center)) * 0.4f);
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
    }

    static Sprite CreateRingSprite(int size)
    {
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        float radius = size * 0.42f;
        float thickness = size * 0.07f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float delta = Mathf.Abs(Vector2.Distance(new Vector2(x, y), center) - radius);
                float alpha = Mathf.Clamp01((thickness - delta) * 0.45f);
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        texture.Apply();
        return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
    }
}
