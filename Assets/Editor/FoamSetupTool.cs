#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using TMPro;

/// <summary>
/// Unity üst menüsünden tüm İSG Yangın ve Kurtarma Senaryosunu tek tıkla kuran editör aracı.
/// Menü: Tools > Yangın > ★ TÜM SENARYOYU OTOMATİK KUR (Tek Tıkla Bitir)
/// </summary>
public static class FoamSetupTool
{
    [MenuItem("Tools/Yangın/★ TÜM SENARYOYU OTOMATİK KUR (Tek Tıkla Bitir)")]
    public static void SetupCompleteScenario()
    {
        Setup();
        SetupFires();
        SetupInfoBoard();
        var smoke = SetupIndoorSmoke();
        var worker = SetupTrappedWorker();
        var usb = SetupUsbFlashDrive();
        SetupCourtyardExit();
        SetupGameManager(smoke, worker, usb);

        EditorSceneManager.MarkAllScenesDirty();
        Debug.Log("✅ [İSG Kurulum] TÜM SENARYO (Tüpler, Pano, Yangınlar, Duman, Mahsur Kalan Çalışan, USBKey_Red, Bahçe Çıkışı ve ISGGameManager) başarıyla kuruldu!");
    }

    [MenuItem("Tools/Yangın/1. Köpük Efektlerini Kur")]
    public static void Setup()
    {
        AudioClip sprayClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/SciFi Warehouse Kit/Demo/Audio/SFX/pressure_release_01.wav");
        int count = 0;

        foreach (var ps in Object.FindObjectsOfType<ParticleSystem>(true))
        {
            if (!ps.gameObject.name.StartsWith("Kopuk_Efekti")) continue;

            Undo.RegisterFullObjectHierarchyUndo(ps.gameObject, "Köpük Kur");

            // 1. Play On Awake kapat, köpük boyutunu (3.5-6.0), hızını (16) ve püskürtme oranını (220) artır
            var main = ps.main;
            main.playOnAwake = false;
            main.startSpeed = 16.0f;
            main.startSize = new ParticleSystem.MinMaxCurve(3.5f, 6.0f);
            main.maxParticles = 2500;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 220.0f;

            var psRenderer = ps.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null) psRenderer.maxParticleSize = 2.0f;

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            // 2. Üst tüpün Tag'ini tespit et ve Kopuk_Efekti'ne de ata
            string detectedTag = DetectTubeTag(ps.transform);
            ps.gameObject.tag = detectedTag;

            // 3. Uzaktan söndürme için Is Trigger Box Collider ekle (lossyScale telafili ~0.6m x 0.6m x 2.8m)
            var box = ps.GetComponent<BoxCollider>();
            if (box == null) box = Undo.AddComponent<BoxCollider>(ps.gameObject);
            box.isTrigger = true;

            Vector3 lossy = ps.transform.lossyScale;
            float sx = Mathf.Abs(lossy.x) > 1e-5f ? 0.6f / Mathf.Abs(lossy.x) : 80f;
            float sy = Mathf.Abs(lossy.y) > 1e-5f ? 0.6f / Mathf.Abs(lossy.y) : 60f;
            float sz = Mathf.Abs(lossy.z) > 1e-5f ? 2.8f / Mathf.Abs(lossy.z) : 185f;

            box.size = new Vector3(sx, sy, sz);
            box.center = new Vector3(0f, 0f, sz * 0.5f);
            box.enabled = false;

            // 4. Tıslama sesi (AudioSource)
            var audioSrc = ps.GetComponent<AudioSource>();
            if (audioSrc == null) audioSrc = Undo.AddComponent<AudioSource>(ps.gameObject);
            audioSrc.playOnAwake = false;
            audioSrc.loop = true;
            audioSrc.spatialBlend = 1f;
            if (sprayClip != null) audioSrc.clip = sprayClip;

            // 5. FoamSprayer ekle ve XR Grab Interactable Activated / Deactivated eventlerine bağla
            var sprayer = ps.GetComponent<FoamSprayer>();
            if (sprayer == null) sprayer = Undo.AddComponent<FoamSprayer>(ps.gameObject);
            sprayer.sprayCollider = box;
            sprayer.grabInteractable = ps.GetComponentInParent<XRGrabInteractable>();
            sprayer.tubeTag = detectedTag;
            sprayer.sprayAudioSource = audioSrc;

            if (sprayer.grabInteractable != null)
            {
                Undo.RecordObject(sprayer.grabInteractable, "XR Grab Events Bağla");
                RemovePersistentTarget(sprayer.grabInteractable.activated, ps);
                RemovePersistentTarget(sprayer.grabInteractable.activated, sprayer);
                RemovePersistentTarget(sprayer.grabInteractable.deactivated, ps);
                RemovePersistentTarget(sprayer.grabInteractable.deactivated, sprayer);

                UnityEventTools.AddVoidPersistentListener(sprayer.grabInteractable.activated, sprayer.StartSpray);
                UnityEventTools.AddVoidPersistentListener(sprayer.grabInteractable.deactivated, sprayer.StopSpray);
                EditorUtility.SetDirty(sprayer.grabInteractable);
            }

            EditorUtility.SetDirty(ps.gameObject);
            count++;
        }

        if (count > 0)
            EditorSceneManager.MarkAllScenesDirty();
        Debug.Log($"[FoamSetup] {count} adet Kopuk_Efekti objesi kuruldu.");
    }

    [MenuItem("Tools/Yangın/2. Alt ve Üst Kat Yangınlarını Kur")]
    public static void SetupFires()
    {
        GameObject fireHazardGO = GameObject.Find("FireHazard");
        if (fireHazardGO == null)
        {
            var existingFire = Object.FindObjectOfType<ExtinguishableFire>(true);
            if (existingFire != null) fireHazardGO = existingFire.gameObject;
        }

        if (fireHazardGO == null)
        {
            Debug.LogError("[FoamSetup] Sahnede FireHazard bulunamadı!");
            return;
        }

        Undo.RegisterFullObjectHierarchyUndo(fireHazardGO, "FireHazard Kur");
        var fireScript = fireHazardGO.GetComponent<ExtinguishableFire>();

        // DropZone üzerindeki MissionTrigger'ı bul
        MissionTrigger validMissionTrigger = null;
        foreach (var mt in Object.FindObjectsOfType<MissionTrigger>(true))
        {
            if (mt.gameObject.name != "fireeffect")
            {
                validMissionTrigger = mt;
                break;
            }
        }

        // fireeffect objesini bul, üzerindeki hatalı MissionTrigger'ları temizle ve FireHazard'a bağla
        GameObject fireEffectGO = GameObject.Find("fireeffect");
        if (fireEffectGO != null)
        {
            Undo.RegisterFullObjectHierarchyUndo(fireEffectGO, "fireeffect Düzelt");
            foreach (var wrongMt in fireEffectGO.GetComponents<MissionTrigger>())
            {
                Undo.DestroyObjectImmediate(wrongMt);
            }
            fireEffectGO.SetActive(false);
            if (fireScript != null)
            {
                fireScript.spreadOrExplosionObject = fireEffectGO;
            }
            EditorUtility.SetDirty(fireEffectGO);
        }

        if (fireScript != null)
        {
            fireScript.correctExtinguisherTag = "KirmiziTup";
            fireScript.explodeOnWrongTube = false;
            fireScript.requireAimAtBase = true;
            if (validMissionTrigger != null && fireScript.statusText == null)
            {
                fireScript.statusText = validMissionTrigger.statusText;
            }
            EditorUtility.SetDirty(fireScript);
        }

        // FireHazard_UstOda yoksa oluştur
        GameObject ustOdaFire = GameObject.Find("FireHazard_UstOda");
        if (ustOdaFire == null)
        {
            ustOdaFire = Object.Instantiate(fireHazardGO);
            ustOdaFire.name = "FireHazard_UstOda";
            Undo.RegisterCreatedObjectUndo(ustOdaFire, "FireHazard_UstOda Oluştur");

            GameObject microwave = GameObject.Find("(Prb)Microwave");
            GameObject kitchen = GameObject.Find("(Prb)KitchenModule");
            if (microwave != null)
                ustOdaFire.transform.position = microwave.transform.position + new Vector3(0f, -1.1f, -0.6f);
            else if (kitchen != null)
                ustOdaFire.transform.position = kitchen.transform.position + new Vector3(0.5f, 0.2f, 1.0f);
            else
                ustOdaFire.transform.position = new Vector3(4.77f, 9.3f, 50.4f);
        }

        var ustScript = ustOdaFire.GetComponent<ExtinguishableFire>();
        if (ustScript != null)
        {
            Undo.RecordObject(ustScript, "FireHazard_UstOda Ayarla");
            ustScript.correctExtinguisherTag = "SariTup";
            ustScript.explodeOnWrongTube = true;
            ustScript.requireAimAtBase = true;
            ustScript.baseHeightTolerance = Mathf.Max(ustScript.baseHeightTolerance, 1.25f);
            ustScript.spreadOrExplosionObject = null;
            if (validMissionTrigger != null)
            {
                if (ustScript.statusText == null) ustScript.statusText = validMissionTrigger.statusText;
                if (ustScript.explosionAudioSource == null) ustScript.explosionAudioSource = validMissionTrigger.explosionAudioSource;
            }

            CreateOrUpdateExtraFire(
                "FireHazard_UstYol_1",
                new Vector3(20.0f, 9.85f, 57.5f),
                "SariTup",
                1.8f,
                true,
                new Vector3(1.8f, 2.0f, 1.8f),
                "<b>ÜST KAT YOL YANGINI</b>\n<size=72%>(SARI TÜP [Köpüklü] ile dibine sıkın!)</size>",
                new Color(1.0f, 0.82f, 0.25f),
                ustScript
            );

            CreateOrUpdateExtraFire(
                "FireHazard_UstYol_2",
                new Vector3(11.85f, 9.85f, 52.85f),
                "SariTup",
                1.8f,
                true,
                new Vector3(1.8f, 2.0f, 1.8f),
                "<b>MUTFAK GİRİŞİ YANGINI</b>\n<size=72%>(SARI TÜP [Köpüklü] ile dibine sıkın!)</size>",
                new Color(1.0f, 0.82f, 0.25f),
                ustScript
            );

            CreateOrUpdateExtraFire(
                "FireHazard_OfisKapi",
                new Vector3(11.85f, 0.95f, 71.09f),
                "SiyahTup",
                2.5f,
                true,
                new Vector3(2.0f, 2.2f, 2.0f),
                "<b>OFİS KAPISI ELEKTRİK YANGINI</b>\n<size=72%>(SİYAH TÜP [CO2] ile dibine sıkın!)</size>",
                new Color(0.55f, 0.88f, 1.0f),
                ustScript
            );

            ustScript.SetFloatingLabel(
                "<b>MUTFAK YANGINI</b>\n<size=72%>(SARI TÜP [Köpüklü] - Çalışanı kurtarmak için önce söndür!)</size>",
                new Color(1.0f, 0.85f, 0.25f)
            );
            EditorUtility.SetDirty(ustScript);
        }
    }

    private static ExtinguishableFire FindFireByName(string objName)
    {
        foreach (var f in Object.FindObjectsOfType<ExtinguishableFire>(true))
        {
            if (f != null && f.gameObject.name == objName)
                return f;
        }
        return null;
    }

    private static ExtinguishableFire CreateOrUpdateExtraFire(
        string objName,
        Vector3 worldPos,
        string tubeTag,
        float duration,
        bool explodeWrong,
        Vector3 colliderSize,
        string labelText,
        Color labelColor,
        ExtinguishableFire template)
    {
        ExtinguishableFire fire = FindFireByName(objName);
        if (fire == null && template != null)
        {
            fire = Object.Instantiate(template, worldPos, Quaternion.identity);
            fire.gameObject.name = objName;
            fire.transform.localScale = Vector3.one;
            Undo.RegisterCreatedObjectUndo(fire.gameObject, objName + " Oluştur");
        }
        if (fire == null) return null;

        Undo.RecordObject(fire, objName + " Ayarla");
        fire.correctExtinguisherTag = tubeTag;
        fire.extinguishDuration = duration;
        fire.requireAimAtBase = true;
        fire.baseHeightTolerance = 1.35f;
        fire.explodeOnWrongTube = explodeWrong;
        fire.spreadOrExplosionObject = null;
        fire.statusText = template.statusText;
        fire.explosionAudioSource = template.explosionAudioSource;

        var box = fire.GetComponent<BoxCollider>();
        if (box == null) box = Undo.AddComponent<BoxCollider>(fire.gameObject);
        box.isTrigger = true;
        box.center = new Vector3(0f, 0.7f, 0f);
        box.size = colliderSize;

        fire.SetFloatingLabel(labelText, labelColor);
        fire.gameObject.SetActive(false);
        EditorUtility.SetDirty(fire.gameObject);
        return fire;
    }

    [InitializeOnLoadMethod]
    private static void AutoSyncBoardAndVrOnLoad()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            EditorUtility.audioMasterMute = false;
            ISGGameManager.FixLegacyEventSystemConflict();

            GameObject oldSigns = GameObject.Find("Acil_Durum_Yon_Tabelalari");
            if (oldSigns != null) Object.DestroyImmediate(oldSigns);
            GameObject oldExit = GameObject.Find("Ana_Kapi_Cikis_Yazisi");
            if (oldExit != null) Object.DestroyImmediate(oldExit);

            foreach (var fire in Object.FindObjectsOfType<ExtinguishableFire>(true))
            {
                fire.HideFloatingLabel();
            }
            GameObject board = GameObject.Find("ISG_Yangin_Bilgi_Tahtasi");
            if (board != null)
            {
                ISGGameManager.ApplyBoardTextAndWhiteTone();
                Transform frame = board.transform.Find("Tahta_Cerceve");
                if (frame != null) SetRendererColor(frame.gameObject, new Color(0.96f, 0.97f, 1.0f));
                Transform surface = board.transform.Find("Tahta_Yuzey");
                if (surface != null) SetRendererColor(surface.gameObject, new Color(0.06f, 0.08f, 0.12f));
                EditorUtility.SetDirty(board);
            }

            foreach (var mt in Object.FindObjectsOfType<MissionTrigger>(true))
            {
                if (mt.gameObject.name == "DropZone")
                {
                    mt.EnsureDropZoneCenteredOnBlueBox();
                    EditorUtility.SetDirty(mt.gameObject);
                }
            }

            foreach (var sprayer in Object.FindObjectsOfType<FoamSprayer>(true))
            {
                sprayer.foamStartSpeed = 16.0f;
                sprayer.foamEmissionRate = 220.0f;
                sprayer.foamMinSize = 3.5f;
                sprayer.foamMaxSize = 6.0f;
                sprayer.ApplyFoamParticleSettings();

                var box = sprayer.GetComponent<BoxCollider>();
                if (box != null)
                {
                    Vector3 lossy = sprayer.transform.lossyScale;
                    float sx = Mathf.Abs(lossy.x) > 1e-5f ? 0.6f / Mathf.Abs(lossy.x) : 80f;
                    float sy = Mathf.Abs(lossy.y) > 1e-5f ? 0.6f / Mathf.Abs(lossy.y) : 60f;
                    float sz = Mathf.Abs(lossy.z) > 1e-5f ? 2.8f / Mathf.Abs(lossy.z) : 185f;
                    box.size = new Vector3(sx, sy, sz);
                    box.center = new Vector3(0f, 0f, sz * 0.5f);
                }
                EditorUtility.SetDirty(sprayer.gameObject);

                var grab = sprayer.grabInteractable != null ? sprayer.grabInteractable : sprayer.GetComponentInParent<XRGrabInteractable>();
                if (grab != null)
                {
                    grab.useDynamicAttach = true;
                    Collider bodyCol = grab.GetComponent<Collider>();
                    if (bodyCol != null && grab.colliders.Count == 0)
                        grab.colliders.Add(bodyCol);
                    EditorUtility.SetDirty(grab);
                }
            }

            // Yürüme sesi, patlama sesi 2D ayarı, USB ayarı, çıkış kapısı ve VR Locomotion ayarlarını otomatik eşitle
            foreach (var courtyard in Object.FindObjectsOfType<CourtyardExitTrigger>(true))
            {
                courtyard.AlignToMainDoor();
                EditorUtility.SetDirty(courtyard.gameObject);
            }

            var gm = Object.FindObjectOfType<ISGGameManager>(true);
            if (gm != null)
            {
                gm.requireUpperFireExtinguishedForRescue = true;
                gm.ConfigureVrLocomotion();
                AttachFootstepAndVictoryAudio(gm);
                if (gm.explosionAudioSource != null)
                {
                    gm.explosionAudioSource.spatialBlend = 0f;
                    gm.explosionAudioSource.volume = 1f;
                    EditorUtility.SetDirty(gm.explosionAudioSource);
                }
                EditorUtility.SetDirty(gm);
            }

            foreach (var usb in Object.FindObjectsOfType<UsbFlashItem>(true))
            {
                var usbGrab = usb.GetComponent<XRGrabInteractable>();
                if (usbGrab != null)
                {
                    usbGrab.enabled = false;
                    EditorUtility.SetDirty(usbGrab);
                }
                Transform lbl = usb.transform.Find("USB_Bilgi_Yazisi");
                if (lbl != null && lbl.TryGetComponent<TextMeshPro>(out var tmp))
                {
                    lbl.localPosition = new Vector3(0f, 0.42f, 0f);
                    tmp.rectTransform.sizeDelta = new Vector2(1.8f, 0.6f);
                    tmp.fontSize = 0.52f;
                    tmp.text = "Flash Disk\n<size=78%>Almak için yanına yaklaş</size>";
                    EditorUtility.SetDirty(tmp);
                }
            }

            foreach (var worker in Object.FindObjectsOfType<TrappedWorkerTrigger>(true))
            {
                if (worker.overheadText != null)
                {
                    worker.overheadText.transform.localPosition = new Vector3(0f, 2.55f, 0f);
                    worker.overheadText.rectTransform.sizeDelta = new Vector2(2.4f, 0.8f);
                    worker.overheadText.fontSize = 0.9f;
                    worker.overheadText.text = "<b>Mahsur Kalan Çalışan</b>\n<size=78%>Kurtarmak için yanına yaklaş</size>";
                    EditorUtility.SetDirty(worker.overheadText);
                }
            }

            ResetTiltedCamerasInternal(false);
        };
    }

    [MenuItem("Tools/Yangın/6. VR Ses Çıkışını Gözlüğe Bağla (Ses Yenile)")]
    public static void RebindVrAudioMenu()
    {
        EditorUtility.audioMasterMute = false;
        AudioListener.pause = false;
        AudioListener.volume = 1.0f;

        AudioConfiguration config = AudioSettings.GetConfiguration();
        AudioSettings.Reset(config);

        foreach (AudioSource src in Object.FindObjectsOfType<AudioSource>(true))
        {
            if (src != null)
            {
                src.mute = false;
                EditorUtility.SetDirty(src);
            }
        }

        if (Application.isPlaying && ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.ForceRebindVrAudioOutput();
        }

        Debug.Log("✅ [İSG Kurulum] Unity ses motoru aktif çıkış cihazına (Oculus Virtual Audio Device) yeniden bağlandı ve Mute kapatıldı!");
    }

    [MenuItem("Tools/Yangın/5. Kamerayı Düzelt (Eğikliği Sıfırla)")]
    public static void FixTiltedCameras()
    {
        ResetTiltedCamerasInternal(true);
        Debug.Log("✅ [İSG Kurulum] Scene View ve VR kamerasının eğikliği (Z-roll) sıfırlandı!");
    }

    private static void ResetTiltedCamerasInternal(bool forceGentlePitch)
    {
        foreach (SceneView sv in SceneView.sceneViews)
        {
            if (sv == null) continue;
            Vector3 e = sv.rotation.eulerAngles;
            float rollDelta = Mathf.Abs(Mathf.DeltaAngle(e.z, 0f));
            if (forceGentlePitch || rollDelta > 0.05f || sv.orthographic || sv.in2DMode)
            {
                float pitch = e.x > 180f ? e.x - 360f : e.x;
                if (Mathf.Abs(pitch) > 80f)
                    pitch = 20f;
                sv.in2DMode = false;
                sv.LookAt(sv.pivot, Quaternion.Euler(pitch, e.y, 0f), sv.size, false, true);
                sv.Repaint();
            }
        }

        GameObject camOffset = GameObject.Find("Camera Offset");
        if (camOffset != null)
        {
            if (camOffset.transform.localRotation != Quaternion.identity)
            {
                Undo.RecordObject(camOffset.transform, "Camera Offset Sıfırla");
                camOffset.transform.localRotation = Quaternion.identity;
                EditorUtility.SetDirty(camOffset.transform);
            }

            Transform rig = camOffset.transform.parent;
            if (rig != null)
            {
                Vector3 rigEuler = rig.eulerAngles;
                if (Mathf.Abs(Mathf.DeltaAngle(rigEuler.x, 0f)) > 0.05f || Mathf.Abs(Mathf.DeltaAngle(rigEuler.z, 0f)) > 0.05f)
                {
                    Undo.RecordObject(rig, "XR Origin Eğikliğini Sıfırla");
                    rig.rotation = Quaternion.Euler(0f, rigEuler.y, 0f);
                    EditorUtility.SetDirty(rig);
                }
            }
        }

        foreach (var cam in Object.FindObjectsOfType<Camera>(true))
        {
            if (cam == null) continue;
            if (cam.CompareTag("MainCamera") || cam.gameObject.name == "Main Camera")
            {
                if (cam.transform.localRotation != Quaternion.identity)
                {
                    Undo.RecordObject(cam.transform, "Main Camera Eğikliğini Sıfırla");
                    cam.transform.localRotation = Quaternion.identity;
                    EditorUtility.SetDirty(cam.transform);
                }
            }
        }
    }

    private static void AttachFootstepAndVictoryAudio(ISGGameManager gm)
    {
        if (gm == null) return;

        var footstep = gm.GetComponent<VrFootstepAudio>();
        if (footstep == null) footstep = Undo.AddComponent<VrFootstepAudio>(gm.gameObject);
        if (footstep.footstepClip == null)
        {
            AudioClip stepClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/SciFi Warehouse Kit/Demo/Audio/SFX/footstep.wav");
            if (stepClip != null) footstep.footstepClip = stepClip;
        }
        footstep.stepVolume = Mathf.Max(footstep.stepVolume, 0.85f);
        EditorUtility.SetDirty(footstep);

        if (gm.confirmAudioClip == null)
        {
            AudioClip confirmClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Samples/XR Interaction Toolkit/3.1.2/Starter Assets/DemoSceneAssets/Audio/Button Pop.wav");
            if (confirmClip != null) gm.confirmAudioClip = confirmClip;
        }

        if (gm.victoryAudioSource == null)
        {
            Transform child = gm.transform.Find("Zafer_Sesi");
            GameObject childGO = child != null ? child.gameObject : new GameObject("Zafer_Sesi");
            if (child == null)
            {
                childGO.transform.SetParent(gm.transform, false);
                Undo.RegisterCreatedObjectUndo(childGO, "Zafer Sesi Oluştur");
            }
            var src = childGO.GetComponent<AudioSource>();
            if (src == null) src = Undo.AddComponent<AudioSource>(childGO);
            src.playOnAwake = false;
            src.loop = false;
            src.spatialBlend = 0f;
            src.volume = 0.65f;
            AudioClip winClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/SciFi Warehouse Kit/Demo/Audio/Music/upbeatfuture.wav");
            if (winClip != null) src.clip = winClip;
            gm.victoryAudioSource = src;
        }
    }

    [MenuItem("Tools/Yangın/4. Dış Binalara Otomatik Collider Ekle")]
    public static void AddCollidersToExteriorBuildings()
    {
        string[] exteriorKeywords = new[] { "Warehouse", "Silo", "HeavyFurnace", "Tank_Horizontal" };
        int addedCount = 0;

        foreach (var mf in Object.FindObjectsOfType<MeshFilter>(true))
        {
            GameObject go = mf.gameObject;
            if (go.GetComponent<Collider>() != null) continue;

            bool isExterior = false;
            for (Transform p = go.transform; p != null; p = p.parent)
            {
                foreach (var kw in exteriorKeywords)
                {
                    if (p.name.Contains(kw))
                    {
                        isExterior = true;
                        break;
                    }
                }
                if (isExterior) break;
            }

            if (!isExterior) continue;

            var col = Undo.AddComponent<BoxCollider>(go);
            EditorUtility.SetDirty(go);
            addedCount++;
        }

        if (addedCount > 0) EditorSceneManager.MarkAllScenesDirty();
        Debug.Log($"[FoamSetup] Dış mekan binalarına/objelerine toplam {addedCount} adet BoxCollider eklendi.");
    }

    [MenuItem("Tools/Yangın/3. İSG Yangın Bilgilendirme Tahtasını Kur")]
    public static void SetupInfoBoard()
    {
        GameObject existing = GameObject.Find("ISG_Yangin_Bilgi_Tahtasi");
        if (existing != null) Undo.DestroyObjectImmediate(existing);

        // Tüplerin (30.47 .. 31.66, 0, 41.8) hemen arkasındaki/yanındaki duvara yerleştir
        GameObject boardRoot = new GameObject("ISG_Yangin_Bilgi_Tahtasi");
        Undo.RegisterCreatedObjectUndo(boardRoot, "İSG Bilgi Tahtası Oluştur");
        boardRoot.transform.position = new Vector3(31.05f, 1.85f, 40.85f);
        boardRoot.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        // Dış Çerçeve (Beyaz Tonu - Gri duvar ve zeminden net ayrılması için)
        GameObject frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
        frame.name = "Tahta_Cerceve";
        frame.transform.SetParent(boardRoot.transform, false);
        frame.transform.localPosition = Vector3.zero;
        frame.transform.localScale = new Vector3(2.70f, 1.78f, 0.03f);
        SetRendererColor(frame, new Color(0.96f, 0.97f, 1.0f));

        // İç Yüzey (Koyu Lacivert/Siyah Pano - Beyaz tonlu yazıların hem ön hem arkada parlak okunması için)
        GameObject panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        panel.name = "Tahta_Yuzey";
        panel.transform.SetParent(boardRoot.transform, false);
        panel.transform.localPosition = Vector3.zero;
        panel.transform.localScale = new Vector3(2.56f, 1.64f, 0.05f);
        SetRendererColor(panel, new Color(0.06f, 0.08f, 0.12f));

        // 3D TextMeshPro ile İSG Tablosu (Ön Yüz ve Arka Yüz)
        CreateBoardText(boardRoot.transform, "Tahta_Yazi_On", new Vector3(0f, 0f, -0.035f), Quaternion.identity);
        CreateBoardText(boardRoot.transform, "Tahta_Yazi_Arka", new Vector3(0f, 0f, 0.035f), Quaternion.Euler(0f, 180f, 0f));

        Debug.Log("[FoamSetup] İSG Yangın Bilgilendirme Tahtası (Ön ve Arka Beyaz Tonlu) güncellendi.", boardRoot);
    }

    private static void CreateBoardText(Transform parent, string name, Vector3 localPos, Quaternion localRot)
    {
        GameObject textGO = new GameObject(name);
        textGO.transform.SetParent(parent, false);
        textGO.transform.localPosition = localPos;
        textGO.transform.localRotation = localRot;

        var tmp = textGO.AddComponent<TextMeshPro>();
        tmp.rectTransform.sizeDelta = new Vector2(2.45f, 1.55f);
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontSize = 0.68f;
        tmp.enableWordWrapping = true;
        tmp.color = new Color(0.96f, 0.97f, 1.0f, 1f); // Beyaz tonu (#F5F8FF)
        tmp.text = ISGGameManager.BOARD_TEXT_CONTENT;
    }

    private static GameObject SetupIndoorSmoke()
    {
        GameObject existing = GameObject.Find("Bina_Duman_Efekti");
        if (existing != null) return existing;

        // Sahnede smokeeffekt varsa onu kopyalayarak bina geneline yayılan bir duman oluştur
        GameObject templateSmoke = GameObject.Find("smokeeffekt");
        GameObject smokeRoot = new GameObject("Bina_Duman_Efekti");
        Undo.RegisterCreatedObjectUndo(smokeRoot, "Bina Duman Efekti Oluştur");
        smokeRoot.transform.position = new Vector3(18f, 1.2f, 52f);

        if (templateSmoke != null)
        {
            // Alt kat ve üst kat koridor/mutfak için 2 duman kaynağı
            Vector3[] positions = new Vector3[]
            {
                new Vector3(18f, 1.0f, 50f),
                new Vector3(16f, 1.0f, 70f),
                new Vector3(6f, 9.2f, 47f)
            };
            for (int i = 0; i < positions.Length; i++)
            {
                var s = Object.Instantiate(templateSmoke, smokeRoot.transform);
                s.name = $"Duman_Kaynagi_{i + 1}";
                s.transform.position = positions[i];
                s.transform.localScale = Vector3.one * 2.5f;
                var ps = s.GetComponent<ParticleSystem>();
                if (ps != null)
                {
                    var main = ps.main;
                    main.playOnAwake = true;
                    main.loop = true;
                }
            }
        }
        smokeRoot.SetActive(false); // 1. yangın sönünce ISGGameManager açacak
        return smokeRoot;
    }

    private static TrappedWorkerTrigger SetupTrappedWorker()
    {
        var existing = Object.FindObjectOfType<TrappedWorkerTrigger>(true);
        if (existing != null) return existing;

        GameObject workerRoot = new GameObject("Mahsur_Kalan_Calisan");
        Undo.RegisterCreatedObjectUndo(workerRoot, "Mahsur Kalan Çalışan Oluştur");

        // Üst kat mutfak (KitchenModule / Microwave) yanında konumlandır
        GameObject kitchen = GameObject.Find("(Prb)KitchenModule");
        if (kitchen != null)
            workerRoot.transform.position = kitchen.transform.position + new Vector3(1.6f, 0f, 2.2f);
        else
            workerRoot.transform.position = new Vector3(5.8f, 9.01f, 43.2f);

        // Çalışan görsel temsili (Kendi 3D insan modelinizi bu objenin içine koyabilirsiniz)
        GameObject visualGroup = new GameObject("Calisan_Model_Grubu");
        visualGroup.transform.SetParent(workerRoot.transform, false);

        // Gövde (Mavi iş tulumu)
        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        body.name = "Govde";
        body.transform.SetParent(visualGroup.transform, false);
        body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
        body.transform.localScale = new Vector3(0.55f, 0.65f, 0.45f);
        Object.DestroyImmediate(body.GetComponent<Collider>());
        SetRendererColor(body, new Color(0.15f, 0.35f, 0.65f));

        // Baş
        GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        head.name = "Bas";
        head.transform.SetParent(visualGroup.transform, false);
        head.transform.localPosition = new Vector3(0f, 1.68f, 0f);
        head.transform.localScale = new Vector3(0.32f, 0.35f, 0.32f);
        Object.DestroyImmediate(head.GetComponent<Collider>());
        SetRendererColor(head, new Color(0.92f, 0.76f, 0.62f));

        // İSG Sarı Baret
        GameObject helmet = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        helmet.name = "ISG_Sari_Baret";
        helmet.transform.SetParent(visualGroup.transform, false);
        helmet.transform.localPosition = new Vector3(0f, 1.80f, 0f);
        helmet.transform.localScale = new Vector3(0.36f, 0.22f, 0.38f);
        Object.DestroyImmediate(helmet.GetComponent<Collider>());
        SetRendererColor(helmet, new Color(1.0f, 0.8f, 0.0f));

        // Baş üstü 3D yardım yazısı
        GameObject labelGO = new GameObject("Calisan_Yardim_Yazisi");
        labelGO.transform.SetParent(workerRoot.transform, false);
        labelGO.transform.localPosition = new Vector3(0f, 2.55f, 0f);
        var tmp = labelGO.AddComponent<TextMeshPro>();
        tmp.rectTransform.sizeDelta = new Vector2(2.4f, 0.8f);
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontSize = 0.9f;
        tmp.color = new Color(1f, 0.85f, 0.3f);
        tmp.text = "<b>Mahsur Kalan Çalışan</b>\n<size=78%>Kurtarmak için yanına yaklaş</size>";

        // Kurtarma Trigger Collider'ı (Genişçe, yanına gelince algılasın)
        var triggerBox = workerRoot.AddComponent<BoxCollider>();
        triggerBox.isTrigger = true;
        triggerBox.center = new Vector3(0f, 1.0f, 0f);
        triggerBox.size = new Vector3(2.2f, 2.2f, 2.2f);

        var workerTrigger = workerRoot.AddComponent<TrappedWorkerTrigger>();
        workerTrigger.overheadText = tmp;

        return workerTrigger;
    }

    private static UsbFlashItem SetupUsbFlashDrive()
    {
        GameObject usbGO = GameObject.Find("USBKey_Red");
        if (usbGO == null)
        {
            Debug.LogWarning("[FoamSetup] Sahnede USBKey_Red bulunamadı!");
            return null;
        }

        Undo.RegisterFullObjectHierarchyUndo(usbGO, "USBKey_Red Kur");

        // Collider yoksa ekle (Hem fiziksel tutma hem de yakın temas için)
        var col = usbGO.GetComponent<BoxCollider>();
        if (col == null) col = Undo.AddComponent<BoxCollider>(usbGO);
        col.size = new Vector3(0.25f, 0.15f, 0.35f);
        col.isTrigger = false;

        // El ile dokunmayı da algılamak için küçük bir trigger collider
        bool hasTrigger = false;
        foreach (var c in usbGO.GetComponents<BoxCollider>())
        {
            if (c.isTrigger) { hasTrigger = true; break; }
        }
        if (!hasTrigger)
        {
            var trig = Undo.AddComponent<BoxCollider>(usbGO);
            trig.isTrigger = true;
            trig.size = new Vector3(0.45f, 0.45f, 0.45f);
        }

        var rb = usbGO.GetComponent<Rigidbody>();
        if (rb == null) rb = Undo.AddComponent<Rigidbody>(usbGO);
        rb.isKinematic = true; // Masanın içinden düşmemesi için kinematik

        var grab = usbGO.GetComponent<XRGrabInteractable>();
        if (grab != null) grab.enabled = false;

        var usbItem = usbGO.GetComponent<UsbFlashItem>();
        if (usbItem == null) usbItem = Undo.AddComponent<UsbFlashItem>(usbGO);

        // Üzerinde bilgi etiketi yoksa ekle
        if (usbGO.transform.Find("USB_Bilgi_Yazisi") == null)
        {
            GameObject labelGO = new GameObject("USB_Bilgi_Yazisi");
            labelGO.transform.SetParent(usbGO.transform, false);
            labelGO.transform.localPosition = new Vector3(0f, 0.42f, 0f);
            var tmp = labelGO.AddComponent<TextMeshPro>();
            tmp.rectTransform.sizeDelta = new Vector2(1.8f, 0.6f);
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.fontSize = 0.52f;
            tmp.color = new Color(1f, 0.85f, 0.2f);
            tmp.text = "Flash Disk\n<size=78%>Almak için yanına yaklaş</size>";
        }

        EditorUtility.SetDirty(usbGO);
        return usbItem;
    }

    private static CourtyardExitTrigger SetupCourtyardExit()
    {
        var existing = Object.FindObjectOfType<CourtyardExitTrigger>(true);
        if (existing != null)
        {
            existing.AlignToMainDoor();
            EditorUtility.SetDirty(existing.gameObject);
            return existing;
        }

        GameObject exitZone = new GameObject("Bahce_Cikis_Alani");
        Undo.RegisterCreatedObjectUndo(exitZone, "Bahçe Çıkış Alanı Oluştur");

        var box = exitZone.AddComponent<BoxCollider>();
        box.isTrigger = true;
        var trigger = exitZone.AddComponent<CourtyardExitTrigger>();
        trigger.AlignToMainDoor();
        EditorUtility.SetDirty(exitZone);
        return trigger;
    }

    private static void SetupGameManager(GameObject smoke, TrappedWorkerTrigger worker, UsbFlashItem usb)
    {
        var gm = Object.FindObjectOfType<ISGGameManager>(true);
        if (gm == null)
        {
            GameObject gmGO = new GameObject("ISGGameManager");
            Undo.RegisterCreatedObjectUndo(gmGO, "ISGGameManager Oluştur");
            gm = gmGO.AddComponent<ISGGameManager>();
        }

        Undo.RecordObject(gm, "ISGGameManager Bağlantıları");

        gm.groundFloorFire = FindFireByName("FireHazard");
        gm.upperFloorFire = FindFireByName("FireHazard_UstOda");

        var path1 = FindFireByName("FireHazard_UstYol_1");
        var path2 = FindFireByName("FireHazard_UstYol_2");
        if (path1 != null && path2 != null)
            gm.upperPathFires = new ExtinguishableFire[] { path1, path2 };
        else if (path1 != null)
            gm.upperPathFires = new ExtinguishableFire[] { path1 };

        gm.officeDoorFire = FindFireByName("FireHazard_OfisKapi");
        gm.requireUpperFireExtinguishedForRescue = true;

        gm.indoorSmokeEffect = smoke;
        gm.trappedWorker = worker;
        gm.usbFlashItem = usb;

        foreach (var mt in Object.FindObjectsOfType<MissionTrigger>(true))
        {
            if (mt.statusText != null)
            {
                gm.statusText = mt.statusText;
                gm.explosionAudioSource = mt.explosionAudioSource;
                break;
            }
        }

        // Siren sesini bağla
        AudioClip sirenClip = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/SciFi Warehouse Kit/Demo/Audio/SFX/siren.wav");
        if (sirenClip != null)
        {
            var alarmSrc = gm.GetComponent<AudioSource>();
            if (alarmSrc == null) alarmSrc = Undo.AddComponent<AudioSource>(gm.gameObject);
            alarmSrc.clip = sirenClip;
            alarmSrc.playOnAwake = false;
            alarmSrc.loop = true;
            alarmSrc.volume = 0.35f;
            gm.alarmAudioSource = alarmSrc;
        }

        AttachFootstepAndVictoryAudio(gm);
        gm.ConfigureVrLocomotion();
        EditorUtility.SetDirty(gm);
    }

    private static void SetRendererColor(GameObject go, Color color)
    {
        var r = go.GetComponent<Renderer>();
        if (r == null) return;

        string folder = "Assets/ISG_Materials";
        if (!AssetDatabase.IsValidFolder(folder))
            AssetDatabase.CreateFolder("Assets", "ISG_Materials");

        string hex = ColorUtility.ToHtmlStringRGBA(color);
        string matPath = $"{folder}/ISG_Mat_{hex}.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            mat = new Material(sh);
            mat.color = color;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            AssetDatabase.CreateAsset(mat, matPath);
        }
        r.sharedMaterial = mat;
    }

    private static void RemovePersistentTarget(UnityEngine.Events.UnityEventBase ev, Object target)
    {
        for (int i = ev.GetPersistentEventCount() - 1; i >= 0; i--)
        {
            if (ev.GetPersistentTarget(i) == target)
                UnityEventTools.RemovePersistentListener(ev, i);
        }
    }

    private static string DetectTubeTag(Transform t)
    {
        for (var p = t; p != null; p = p.parent)
        {
            if (p.CompareTag("KirmiziTup") || p.CompareTag("SariTup") || p.CompareTag("SiyahTup")) return p.tag;
            string n = p.name.ToLowerInvariant();
            if (n.Contains("kirmizi")) return "KirmiziTup";
            if (n.Contains("sari")) return "SariTup";
            if (n.Contains("siyah")) return "SiyahTup";
        }
        Debug.LogWarning("[FoamSetup] Tüp tipi bulunamadı, KirmiziTup atandı: " + t.name, t);
        return "KirmiziTup";
    }
}
#endif
