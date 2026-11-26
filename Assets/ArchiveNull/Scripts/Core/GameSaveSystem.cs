using System;
using System.Collections.Generic;
using System.IO;
using ArchiveNull.Evidence;
using ArchiveNull.InvestigationBoard;
using UnityEngine;
using UnityEngine.SceneManagement;

[DisallowMultipleComponent]
public sealed class GameSaveSystem : MonoBehaviour
{
    private const string MainMenuSceneName = "MainMenu";
    private const string SaveFileName = "autosave.json";
    private const string LastContextPref = "archive.save.last_context";
    private const string ContextOffice = "Office";
    private const string ContextMemory = "Memory";
    private static GameSaveSystem instance;
    private static bool laboratorySession;

    [SerializeField] private float autosaveInterval = 12f;

    private float nextAutosaveTime;
    private bool loaded;
    private readonly Dictionary<string, PlayerPoseRecord> memoryPositions = new();

    [Serializable]
    private sealed class SaveData
    {
        public int version = 1;
        public string activeScene;
        public bool hasPlayerTransform;
        public float playerX;
        public float playerY;
        public float playerZ;
        public float playerYaw;
        public List<EvidenceRecord> evidence = new();
        public List<EvidenceRecord> photos = new();
        public List<EvidenceMarkerPlacement.Record> markers = new();
        public List<PlayerPoseRecord> memoryPositions = new();
        public bool caseCompleted;
        public GameTelemetry.Progress telemetry;
        public List<StringPair> notes = new();
        public string operatorNotes;
        public List<Vector2Record> cardPositions = new();
        public List<Vector2Record> worldPhotoPositions = new();
        public List<StringPair> evidenceZones = new();
        public List<string> connections = new();
        public List<string> unlockedConclusions = new();
        public List<IntRecord> timelineSlots = new();
    }

    [Serializable]
    private sealed class PlayerPoseRecord
    {
        public string scene;
        public Vector3 position;
        public float yaw;
    }

    [Serializable]
    private sealed class EvidenceRecord
    {
        public string id;
        public string name;
        public string description;
        public string narrativeLine;
        public string hintText;
        public EvidenceCategory category;
        public string sourceScene;
        public string photoFile;
    }

    [Serializable]
    private sealed class StringPair
    {
        public string key;
        public string value;
    }

    [Serializable]
    private sealed class Vector2Record
    {
        public string key;
        public float x;
        public float y;
    }

    [Serializable]
    private sealed class IntRecord
    {
        public string key;
        public int value;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Install()
    {
        laboratorySession = SceneManager.GetActiveScene().name == "MechanicsLab";
#if UNITY_EDITOR
        laboratorySession |= Array.IndexOf(Environment.GetCommandLineArgs(), "-archive-editor-test") >= 0;
        laboratorySession |= UnityEditor.SessionState.GetBool("archive.mechanics.test", false);
#endif
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        SceneManager.sceneLoaded += HandleSceneLoaded;
        HandleSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (instance != null)
        {
            instance.LoadIfNeeded();
            instance.RestoreMemoryPosition(scene.name);
            return;
        }

        GameObject host = new("GameSaveSystem");
        instance = host.AddComponent<GameSaveSystem>();
        DontDestroyOnLoad(host);
        instance.LoadIfNeeded();
    }

    private void OnEnable()
    {
        EvidenceInventory.Instance.OnInventoryChanged += MarkAutosaveSoon;
        PhotoAlbum.Changed += MarkAutosaveSoon;
    }

    private void OnDisable()
    {
        PhotoAlbum.Changed -= MarkAutosaveSoon;
        if (EvidenceInventory.ExistingInstance != null)
        {
            EvidenceInventory.ExistingInstance.OnInventoryChanged -= MarkAutosaveSoon;
        }
    }

    private void Update()
    {
        if (Time.unscaledTime >= nextAutosaveTime)
        {
            Save();
            nextAutosaveTime = Time.unscaledTime + autosaveInterval;
        }
    }

    private void OnApplicationPause(bool pause)
    {
        if (pause)
        {
            Save();
        }
    }

    private void OnApplicationQuit()
    {
        Save();
    }

    public static void SaveNow()
    {
        instance?.Save();
    }

    private void LoadIfNeeded()
    {
        if (loaded)
        {
            return;
        }

        loaded = true;
        Load();
        nextAutosaveTime = Time.unscaledTime + autosaveInterval;
    }

    private void MarkAutosaveSoon()
    {
        nextAutosaveTime = Mathf.Min(nextAutosaveTime, Time.unscaledTime + 0.8f);
    }

    private void Save()
    {
        if (!loaded) return;
        try
        {
            SaveData data = BuildSaveData();
            Directory.CreateDirectory(SaveDirectory);
            string pending = SavePath + ".tmp";
            File.WriteAllText(pending, JsonUtility.ToJson(data, true));
            if (File.Exists(SavePath)) File.Replace(pending, SavePath, SavePath + ".bak");
            else File.Move(pending, SavePath);
            if (!laboratorySession) PlayerPrefs.SetString(LastContextPref, data.activeScene == MainMenuSceneName ? ContextOffice : ContextMemory);
            PlayerPrefs.Save();
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Save] No se pudo guardar: " + exception.Message);
        }
    }

    private SaveData BuildSaveData()
    {
        SaveData data = new()
        {
            telemetry = GameTelemetry.CaptureProgress(),
            activeScene = SceneManager.GetActiveScene().name,
            operatorNotes = EvidenceInventory.Instance.GetOperatorNotes()
        };
        data.caseCompleted = PlayerPrefs.GetInt(ArchiveNull.Accusation.AccusationPanel.CaseCompletedPref, 0) == 1;

        FirstPersonMovement movement = FindAnyObjectByType<FirstPersonMovement>();
        if (movement != null)
        {
            Vector3 safePosition = movement.LastSafePosition;
            Quaternion safeRotation = movement.LastSafeRotation;
            data.hasPlayerTransform = true;
            data.playerX = safePosition.x;
            data.playerY = safePosition.y;
            data.playerZ = safePosition.z;
            data.playerYaw = safeRotation.eulerAngles.y;
            memoryPositions[data.activeScene] = new PlayerPoseRecord { scene = data.activeScene, position = safePosition, yaw = data.playerYaw };
        }
        data.memoryPositions.AddRange(memoryPositions.Values);
        data.markers=EvidenceMarkerPlacement.CaptureRecords();

        IReadOnlyList<EvidenceData> evidence = EvidenceInventory.Instance.GetAllEvidence();
        for (int i = 0; i < evidence.Count; i++)
        {
            EvidenceData item = evidence[i];
            if (item == null || string.IsNullOrWhiteSpace(item.evidenceId))
            {
                continue;
            }

            data.evidence.Add(new EvidenceRecord
            {
                id = item.evidenceId,
                name = item.evidenceName,
                description = item.description,
                narrativeLine = item.narrativeLine,
                hintText = item.hintText,
                category = item.category,
                sourceScene = item.sourceSceneName,
                photoFile = SaveEvidencePhoto(item)
            });
        }

        foreach (KeyValuePair<string, string> note in EvidenceInventory.Instance.GetAllNotes())
        {
            data.notes.Add(new StringPair { key = note.Key, value = note.Value });
        }

        foreach (EvidenceData photo in PhotoAlbum.Photos)
            data.photos.Add(new EvidenceRecord { id = photo.evidenceId, name = photo.evidenceName,
                description = photo.description, sourceScene = photo.sourceSceneName, photoFile = SaveEvidencePhoto(photo) });

        AddVectorRecords(data.cardPositions, BoardSessionState.CardPositions);
        AddVectorRecords(data.worldPhotoPositions, BoardSessionState.WorldPhotoPositions);
        AddStringPairs(data.evidenceZones, BoardSessionState.EvidenceZones);
        data.connections.AddRange(BoardSessionState.Connections);
        data.unlockedConclusions.AddRange(BoardSessionState.UnlockedConclusions);

        foreach (KeyValuePair<string, int> slot in BoardSessionState.TimelineSlots)
        {
            data.timelineSlots.Add(new IntRecord { key = slot.Key, value = slot.Value });
        }

        return data;
    }

    private void Load()
    {
        if (!File.Exists(SavePath))
        {
            return;
        }

        SaveData data = ReadSave();
        if (data == null)
        {
            return;
        }

        GameTelemetry.RestoreProgress(data.telemetry);
        BoardSessionState.Clear();
        RestoreBoardData(data);
        memoryPositions.Clear();
        if (data.memoryPositions != null)
            foreach (PlayerPoseRecord pose in data.memoryPositions)
                if (pose != null && !string.IsNullOrEmpty(pose.scene)) memoryPositions[pose.scene] = pose;
        if (data.hasPlayerTransform && !memoryPositions.ContainsKey(data.activeScene))
            memoryPositions[data.activeScene] = new PlayerPoseRecord { scene = data.activeScene,
                position = new Vector3(data.playerX, data.playerY, data.playerZ), yaw = data.playerYaw };
        PlayerPrefs.SetInt(ArchiveNull.Accusation.AccusationPanel.CaseCompletedPref, data.caseCompleted ? 1 : 0);
        EvidenceInventory.Instance.RestoreEvidence(CreateEvidence(data.evidence));
        EvidenceInventory.Instance.RestoreNotes(ToDictionary(data.notes), data.operatorNotes);
        PhotoAlbum.Restore(CreateEvidence(data.photos));
        EvidenceMarkerPlacement.RestoreRecords(data.markers);
        TryRestorePlayerTransform(data);
        RestoreMemoryPosition(SceneManager.GetActiveScene().name);
    }

    private void RestoreMemoryPosition(string scene)
    {
        if (scene == MainMenuSceneName || !memoryPositions.TryGetValue(scene, out PlayerPoseRecord pose)) return;
        FirstPersonMovement movement = FindAnyObjectByType<FirstPersonMovement>();
        if (movement != null) movement.TryRestorePosition(pose.position, Quaternion.Euler(0f, pose.yaw, 0f));
    }

    private static void TryRestorePlayerTransform(SaveData data)
    {
        if(SceneManager.GetActiveScene().name==MainMenuSceneName) return;
        if (data == null || !data.hasPlayerTransform || !string.Equals(data.activeScene, SceneManager.GetActiveScene().name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        FirstPersonMovement movement = FindAnyObjectByType<FirstPersonMovement>();
        if (movement == null)
        {
            return;
        }

        movement.TryRestorePosition(
            new Vector3(data.playerX, data.playerY, data.playerZ),
            Quaternion.Euler(0f, data.playerYaw, 0f));
    }

    public static void MarkOfficeContext()
    {
        PlayerPrefs.SetString(LastContextPref, ContextOffice);
        PlayerPrefs.Save();
    }

    public static bool TryLoadSavedMemoryScene()
    {
        if (!string.Equals(PlayerPrefs.GetString(LastContextPref, ContextOffice), ContextMemory, StringComparison.OrdinalIgnoreCase) || !File.Exists(SavePath))
        {
            return false;
        }

        SaveData data = ReadSave();
        if (data == null || string.IsNullOrWhiteSpace(data.activeScene) || string.Equals(data.activeScene, MainMenuSceneName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!Application.CanStreamedLevelBeLoaded(data.activeScene)) return false;
        SceneManager.LoadScene(data.activeScene, LoadSceneMode.Single);
        return true;
    }

    public static void DeleteAllGameplayData()
    {
        if (Directory.Exists(SaveDirectory))
        {
            Directory.Delete(SaveDirectory, true);
        }

        BoardSessionState.Clear();
        PhotoAlbum.Restore(null);
        EvidenceMarkerPlacement.RestoreRecords(null);
        instance?.memoryPositions.Clear();
        EvidenceInventory.Instance.RestoreEvidence(Array.Empty<EvidenceData>());
        EvidenceInventory.Instance.RestoreNotes(new Dictionary<string, string>(), string.Empty);
        PlayerAssistanceSettings.ResetHelpProgress();
        PlayerPrefs.DeleteKey("crt.archive.unlocked");
        PlayerPrefs.DeleteKey("crt.archive.mounted");
        PlayerPrefs.DeleteKey("archive.memory.contractor_office.unlocked");
        PlayerPrefs.DeleteKey("archive.intro.detective.seen");
        PlayerPrefs.DeleteKey("archive.intro.detective.v2.seen");
        PlayerPrefs.DeleteKey("archive.narrative.memory01.intro.completed");
        PlayerPrefs.DeleteKey("archive.office.casefile.discovered");
        PlayerPrefs.DeleteKey(ArchiveNull.Accusation.AccusationPanel.CaseCompletedPref);
        PlayerPrefs.DeleteKey(ArchiveNull.UI.OfficeDissolveTransition.PendingOfficeRebuildPref);
        MarkOfficeContext();
        GameTelemetry.NewRun();
        SaveNow();
    }

    private static void RestoreBoardData(SaveData data)
    {
        RestoreVectorRecords(data.cardPositions, BoardSessionState.CardPositions);
        RestoreVectorRecords(data.worldPhotoPositions, BoardSessionState.WorldPhotoPositions);
        foreach (StringPair pair in data.evidenceZones)
        {
            if (!string.IsNullOrWhiteSpace(pair.key))
            {
                BoardSessionState.EvidenceZones[pair.key] = pair.value;
            }
        }

        foreach (string key in data.connections)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                BoardSessionState.Connections.Add(key);
            }
        }

        foreach (string conclusion in data.unlockedConclusions)
        {
            if (!string.IsNullOrWhiteSpace(conclusion))
            {
                BoardSessionState.UnlockedConclusions.Add(conclusion);
            }
        }

        foreach (IntRecord slot in data.timelineSlots)
        {
            if (!string.IsNullOrWhiteSpace(slot.key))
            {
                BoardSessionState.TimelineSlots[slot.key] = slot.value;
            }
        }
    }

    private static List<EvidenceData> CreateEvidence(List<EvidenceRecord> records)
    {
        List<EvidenceData> evidence = new();
        if (records == null)
        {
            return evidence;
        }

        foreach (EvidenceRecord record in records)
        {
            if (record == null || string.IsNullOrWhiteSpace(record.id))
            {
                continue;
            }

            EvidenceData data = ScriptableObject.CreateInstance<EvidenceData>();
            data.name = record.id + "_SavedEvidence";
            data.evidenceId = record.id;
            data.evidenceName = record.name;
            data.description = record.description;
            data.narrativeLine = record.narrativeLine;
            data.hintText = record.hintText;
            data.category = record.category;
            data.sourceSceneName = record.sourceScene;
            if (record.id == "phone_messages" || record.id == "phone_call_log")
                data.photoSprite = Resources.Load<Sprite>(record.id);
            data.photoSprite ??= LoadSprite(record.photoFile);
            if (data.photoSprite == null && (record.id == "f1_house_phone" || record.id == "f1_ofice_factura1"))
                data.photoSprite = Resources.Load<Sprite>(record.id);
            evidence.Add(data);
        }

        return evidence;
    }

    private static Dictionary<string, string> ToDictionary(List<StringPair> pairs)
    {
        Dictionary<string, string> result = new();
        if (pairs == null)
        {
            return result;
        }

        foreach (StringPair pair in pairs)
        {
            if (!string.IsNullOrWhiteSpace(pair.key))
            {
                result[pair.key] = pair.value ?? string.Empty;
            }
        }

        return result;
    }

    private static string SaveEvidencePhoto(EvidenceData data)
    {
        Texture2D texture = data != null && data.photoSprite != null ? data.photoSprite.texture : null;
        if (texture == null)
        {
            return string.Empty;
        }

        try
        {
            string fileName = SanitizeFileName(data.evidenceId) + ".png";
            string path = Path.Combine(PhotoDirectory, fileName);
            Directory.CreateDirectory(PhotoDirectory);
            if (File.Exists(path))
            {
                return fileName;
            }

            byte[] png;
            if (texture.isReadable && (texture.format == TextureFormat.RGB24 || texture.format == TextureFormat.RGBA32))
                png = texture.EncodeToPNG();
            else
            {
                RenderTexture previous = RenderTexture.active;
                RenderTexture temporary = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
                Texture2D readable = new(texture.width, texture.height, TextureFormat.RGBA32, false);
                try
                {
                    Graphics.Blit(texture, temporary);
                    RenderTexture.active = temporary;
                    readable.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                    readable.Apply();
                    png = readable.EncodeToPNG();
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(temporary);
                    Destroy(readable);
                }
            }
            File.WriteAllBytes(path, png);
            return fileName;
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[Save] No se pudo guardar foto de evidencia: " + exception.Message);
            return string.Empty;
        }
    }

    private static Sprite LoadSprite(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        string path = Path.Combine(PhotoDirectory, Path.GetFileName(fileName));
        if (!File.Exists(path))
        {
            return null;
        }

        Texture2D texture = new(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!texture.LoadImage(File.ReadAllBytes(path))) { Destroy(texture); return null; }
        }
        catch (Exception exception)
        {
            Destroy(texture);
            Debug.LogWarning("[Save] Foto no disponible: " + exception.Message);
            return null;
        }

        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
    }

    private static void AddVectorRecords(List<Vector2Record> records, Dictionary<string, Vector2> source)
    {
        foreach (KeyValuePair<string, Vector2> entry in source)
        {
            records.Add(new Vector2Record { key = entry.Key, x = entry.Value.x, y = entry.Value.y });
        }
    }

    private static void RestoreVectorRecords(List<Vector2Record> records, Dictionary<string, Vector2> target)
    {
        if (records == null)
        {
            return;
        }

        foreach (Vector2Record record in records)
        {
            if (!string.IsNullOrWhiteSpace(record.key))
            {
                target[record.key] = new Vector2(record.x, record.y);
            }
        }
    }

    private static void AddStringPairs(List<StringPair> records, Dictionary<string, string> source)
    {
        foreach (KeyValuePair<string, string> entry in source)
        {
            records.Add(new StringPair { key = entry.Key, value = entry.Value });
        }
    }

    private static string SanitizeFileName(string value)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(invalid, '_');
        }

        return value;
    }

    private static string SaveDirectory
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
#if UNITY_EDITOR
            if (UnityEditor.SessionState.GetBool("archive.feedback.test", false))
                return Path.Combine(Application.persistentDataPath,"FeedbackValidation",UnityEditor.SessionState.GetString("archive.feedback.run","current"),"Saves");
#endif
            if (laboratorySession) return Path.Combine(Application.persistentDataPath, "MechanicsLab", "Saves");
            if (PlayableCaseSmokeTest.Requested) return Path.Combine(Application.persistentDataPath, "Validation", System.Diagnostics.Process.GetCurrentProcess().Id.ToString(), "Saves");
#endif
            return Path.Combine(Application.persistentDataPath, "Saves");
        }
    }
    private static SaveData ReadSave()
    {
        foreach (string path in new[] { SavePath, SavePath + ".bak" })
        {
            if (!File.Exists(path)) continue;
            try
            {
                SaveData data = JsonUtility.FromJson<SaveData>(File.ReadAllText(path));
                if (data != null && !string.IsNullOrEmpty(data.activeScene))
                {
                    data.evidence ??= new(); data.photos ??= new(); data.notes ??= new();
                    data.cardPositions ??= new(); data.worldPhotoPositions ??= new(); data.evidenceZones ??= new();
                    data.connections ??= new(); data.unlockedConclusions ??= new(); data.timelineSlots ??= new();
                    return data;
                }
            }
            catch (Exception exception) { Debug.LogWarning("[Save] Archivo inválido: " + exception.Message); }
        }
        return null;
    }

    public static void DeletePhotoFile(string id)
    {
        if (string.IsNullOrEmpty(id) || !id.StartsWith("photo_", StringComparison.Ordinal)) return;
        try { File.Delete(Path.Combine(PhotoDirectory, SanitizeFileName(id) + ".png")); }
        catch (Exception exception) { Debug.LogWarning("[Save] No se pudo eliminar la foto: " + exception.Message); }
    }
    private static string PhotoDirectory => Path.Combine(SaveDirectory, "EvidencePhotos");
    private static string SavePath => Path.Combine(SaveDirectory, SaveFileName);
}
