// In-engine validation for an isolated Windows test account. No input is sent to
// the desktop. The same public methods used by the game menus drive the test.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using BepInEx;
using DressmakerMods;
using Framework;
using UnityEngine;

[BepInPlugin("community.dressmaker.photocheck", "Recovered dress Photo Mode check", "1.0.0")]
[BepInDependency("yuu.dressmaker.mods", "0.7.10")]
public sealed class NativePhotoCheck : BaseUnityPlugin
{
    private string output;
    private ModContext owner;

    private void Awake()
    {
        if (!String.Equals(Environment.UserName, "DressmakerTest", StringComparison.OrdinalIgnoreCase)) return;
        string marker = Path.Combine(Paths.GameRootPath, "photo-check.once");
        if (!File.Exists(marker) || File.ReadAllText(marker).Trim() != "slot0") return;
        output = Path.Combine(Paths.BepInExRootPath, "PhotoEvidence", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        File.Move(marker, Path.Combine(output, "request.txt"));
        owner = ModLoaderApi.Register(this);
        ModLifecycleApi.WhenContentReady(owner, delegate { StartCoroutine(Observe()); });
    }

    private void OnDestroy()
    {
        if (owner != null) owner.Dispose();
    }

    private void Record(string message)
    {
        Logger.LogInfo(message);
        File.AppendAllText(Path.Combine(output, "sequence.txt"), DateTime.UtcNow.ToString("o") + " " + message + "\n");
    }

    private IEnumerator Observe()
    {
        IEnumerator steps = Run();
        for (;;)
        {
            bool more;
            try { more = steps.MoveNext(); }
            catch (Exception e)
            {
                Record("Failed: " + e);
                yield break;
            }
            if (!more) yield break;
            yield return steps.Current;
        }
    }

    private void Capture(string name)
    {
        Texture2D frame = ScreenCapture.CaptureScreenshotAsTexture();
        if (frame == null || frame.width < 320) throw new IOException("No usable native game frame");
        try { File.WriteAllBytes(Path.Combine(output, name + ".png"), frame.EncodeToPNG()); }
        finally { Destroy(frame); }
        Record("Captured " + name);
    }

    private IEnumerator Run()
    {
        Application.runInBackground = true;
        float deadline = Time.realtimeSinceStartup + 90f;
        TitleScreen title;
        while ((title = UnityEngine.Object.FindFirstObjectByType<TitleScreen>()) == null)
        {
            if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("Title screen");
            yield return null;
        }
        yield return new WaitForSecondsRealtime(2f);
        title.Play();
        var slot = title.saveSlotPopup.slots.Single(button => button.slot == 0);
        if (!slot.Occupied) throw new InvalidDataException("The test slot was empty at the title screen");
        Record("Opening occupied test slot");
        slot.OnClicked();
        deadline = Time.realtimeSinceStartup + 90f;
        while (!SingletonBehaviour<GameManager>.HasInstance ||
               !PlayerProgress.HasSaveLoaded || SingletonBehaviour<GameManager>.Instance.CurrentScene != GameManager.Scene.FrontDesk)
        {
            if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("Loading the front desk");
            yield return null;
        }
        var manager = SingletonBehaviour<GameManager>.Instance;
        if (PlayerProgress.Current.completedQuests.Count != 1) throw new InvalidDataException("Expected one completed dress");
        yield return new WaitForSecondsRealtime(1.5f);
        manager.SetSceneSketchbook();
        yield return new WaitForSecondsRealtime(1.5f);
        var book = manager.Sketchbook;
        for (int i = 0; i < 4 && book.ViewingSection != Sketchbook.SketchbookSection.OldDresses; i++)
        {
            book.ViewPreviousDress();
            yield return new WaitForSecondsRealtime(1.2f);
        }
        if (book.ViewingSection != Sketchbook.SketchbookSection.OldDresses)
            throw new InvalidDataException("Sketchbook could not find the archived commission");
        yield return new WaitForEndOfFrame();
        Capture("01-sketchbook");
        book.EnterPhotoMode();
        yield return new WaitForSecondsRealtime(2.5f);
        if (manager.CurrentScene != GameManager.Scene.Photo) throw new InvalidDataException("No reconstructed dress in Photo Mode");
        var mannequin = SingletonBehaviour<PhotoScene>.Instance.mannequin;
        Quaternion before = mannequin.transform.rotation;
        yield return new WaitForEndOfFrame();
        Capture("02-photo");
        deadline = Time.realtimeSinceStartup + 12f;
        while (Quaternion.Angle(before, mannequin.transform.rotation) < 65f)
        {
            if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("Mannequin failed to rotate");
            mannequin.Spin(1f);
            yield return null;
        }
        Record("Mannequin rotated " + Quaternion.Angle(before, mannequin.transform.rotation) + " degrees");
        yield return new WaitForEndOfFrame();
        Capture("03-rotated");
        var menu = Resources.FindObjectsOfTypeAll<PauseMenu>().Single(m => m.gameObject.scene == manager.gameObject.scene);
        Record("Invoking Save and Quit");
        menu.SaveQuit();
    }
}
