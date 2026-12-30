using System.Collections.Generic;
using UnityEngine;

// Puts a sword, torch or clipboard on the tracked box, and a dungeon around you.
// TangibleBox is not changed: this only hides its built-in shape and hangs the new model in the same place.
public class DemoProps : MonoBehaviour
{
    public enum Item { Sword, Torch, Clipboard }

    [Header("What is in your hand")]
    public Item item = Item.Sword;
    [Tooltip("Slide the model along the grip, in metres")]
    public float gripOffset = 0f;
    [Tooltip("Turn it round the grip, in degrees")]
    public float spin = 0f;
    [Tooltip("When the clipboard first appears, turn its page to whichever side of the box faces you")]
    public bool facePageToMe = true;

    [Header("Dungeon")]
    public bool showDungeon = true;
    [Tooltip("Raise or lower the floor if it looks wrong, in metres")]
    public float floorOffset = 0f;

    [Header("Controls inside the headset")]
    [Tooltip("A or X: dungeon on/off. B or Y: next item")]
    public bool controllerButtons = true;

    [Header("Filled in by the menu, leave these alone")]
    public GameObject swordModel, torchModel, clipboardModel, dungeon;

    Transform holder;
    GameObject current;
    Item shown;
    bool placed, faced;
    float pageTurn;

    // While someone is searching for the box: the object TangibleBox moves is called "Held ...".
    static Transform FindHeld()
    {
        foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (t.parent == null && t.name.StartsWith("Held ")) return t;
        return null;
    }

    void Start()
    {
        if (dungeon != null) dungeon.SetActive(showDungeon);
        foreach (var g in new[] { swordModel, torchModel, clipboardModel }) if (g != null) g.SetActive(false);
    }

    void Controls()
    {
        // A pinching hand can also report button A, and gripping the box is a pinch.
        // So the buttons only count while a real controller is the active one.
        const OVRInput.Controller touch = OVRInput.Controller.Touch;
        if (controllerButtons && (OVRInput.GetActiveController() & touch) != 0)
        {
            if (OVRInput.GetDown(OVRInput.RawButton.A, touch) || OVRInput.GetDown(OVRInput.RawButton.X, touch)) showDungeon = !showDungeon;
            if (OVRInput.GetDown(OVRInput.RawButton.B, touch) || OVRInput.GetDown(OVRInput.RawButton.Y, touch)) item = (Item)(((int)item + 1) % 3);
        }
    }

    void Update()
    {
        Controls();
        if (!placed && Time.timeSinceLevelLoad > 1f) PlaceDungeon();
        if (dungeon != null && dungeon.activeSelf != showDungeon) dungeon.SetActive(showDungeon);

        if (holder == null)
        {
            if (Time.frameCount % 15 != 0) return;
            var held = FindHeld();
            if (held == null) return;
            foreach (var r in held.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            var inner = held.Find("model");
            holder = inner != null ? inner : held;
            current = null;
        }
        if (current == null || shown != item)
        {
            if (current != null) Destroy(current);
            var from = item == Item.Sword ? swordModel : item == Item.Torch ? torchModel : clipboardModel;
            if (from == null) return;
            current = Instantiate(from, holder, false);
            current.name = "New " + item;
            current.SetActive(true);
            shown = item;
            faced = false;
            pageTurn = 0f;
        }
        // Only once, so it stays locked to the box after that.
        if (item == Item.Clipboard && facePageToMe && !faced && current.activeInHierarchy && Camera.main != null)
        {
            var me = holder.InverseTransformPoint(Camera.main.transform.position);
            pageTurn = Mathf.Round(Mathf.Atan2(me.x, me.z) * Mathf.Rad2Deg / 90f) * 90f;
            faced = true;
        }
        current.transform.localPosition = new Vector3(0f, gripOffset, 0f);
        current.transform.localRotation = Quaternion.AngleAxis(spin + pageTurn, Vector3.up);
    }

    // Centre the room on you, with its floor on the real floor.
    void PlaceDungeon()
    {
        var cam = Camera.main;
        if (dungeon == null || cam == null) return;
        placed = true;
        var eye = cam.transform.position;
        var rig = cam.transform.root.position.y;
        // If the headset counts height from the floor, the eyes are well above the rig. If not, assume standing.
        float floor = eye.y - rig > 0.7f ? rig : eye.y - 1.6f;
        var look = cam.transform.forward; look.y = 0f;
        dungeon.transform.position = new Vector3(eye.x, floor + floorOffset, eye.z);
        if (look.sqrMagnitude > 0.01f) dungeon.transform.rotation = Quaternion.LookRotation(look);
    }

    [ContextMenu("Put the dungeon around me again")]
    public void Recentre() { placed = false; }
}
