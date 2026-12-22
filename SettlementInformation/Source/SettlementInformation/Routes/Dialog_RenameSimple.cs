using System;
using UnityEngine;
using Verse;

namespace SettlementInformation.Routes
{
    // Small text-entry window for renaming a marker or a route.
    public class Dialog_RenameSimple : Window
    {
        private readonly string title;
        private string text;
        private readonly Action<string> onOk;
        private bool focused;

        public Dialog_RenameSimple(string title, string current, Action<string> onOk)
        {
            this.title = title;
            this.text = current;
            this.onOk = onOk;
            forcePause = true;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = true;
            closeOnAccept = false;
        }

        public override Vector2 InitialSize { get { return new Vector2(360f, 150f); } }

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Small;
            Widgets.Label(new Rect(0f, 0f, inRect.width, 28f), title);
            bool enter = Event.current.type == EventType.KeyDown && (Event.current.keyCode == KeyCode.Return || Event.current.keyCode == KeyCode.KeypadEnter);
            GUI.SetNextControlName("SI_Rename");
            text = Widgets.TextField(new Rect(0f, 34f, inRect.width, 30f), text);
            if (!focused)
            {
                GUI.FocusControl("SI_Rename");
                focused = true;
            }
            if (Widgets.ButtonText(new Rect(inRect.width / 2f - 60f, inRect.height - 36f, 120f, 32f), "OK") || enter)
            {
                if (enter) Event.current.Use();
                onOk(text);
                Close();
            }
        }
    }
}
