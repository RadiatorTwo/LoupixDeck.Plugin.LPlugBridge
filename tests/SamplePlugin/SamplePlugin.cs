namespace Loupedeck.SamplePlugin
{
    using System;

    public class SamplePlugin : Plugin
    {
        public override Boolean UsesApplicationApiOnly => true;

        public override Boolean HasNoApplication => true;

        public override void Load() { }

        public override void Unload() { }
    }

    // A press action with a live image, and one that sends a shortcut.
    public class GreetCommand : PluginDynamicCommand
    {
        private Int32 _presses;

        public GreetCommand() : base("Greet", "Counts presses", "Sample") { }

        protected override void RunCommand(String actionParameter)
        {
            this._presses++;
            this.ActionImageChanged();
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize) =>
            "Greet " + this._presses;

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            using (var builder = new BitmapBuilder(imageSize))
            {
                builder.Clear(BitmapColor.Black);
                builder.DrawText("Hi " + this._presses);
                return builder.ToImage();
            }
        }
    }

    public class ShortcutCommand : PluginDynamicCommand
    {
        public ShortcutCommand() : base("Shortcut", "Sends Ctrl+Shift+M", "Sample") { }

        protected override void RunCommand(String actionParameter) =>
            this.Plugin.KeyboardApi.SendShortcut(VirtualKeyCode.KeyM, ModifierKey.Control | ModifierKey.Shift);
    }

    public class CounterAdjustment : PluginDynamicAdjustment
    {
        private Int32 _value;

        public CounterAdjustment() : base("Counter", "Counts ticks", "Sample", hasReset: true) { }

        protected override void ApplyAdjustment(String actionParameter, Int32 diff)
        {
            this._value += diff;
            this.AdjustmentValueChanged();
        }

        protected override void RunCommand(String actionParameter)
        {
            this._value = 0;
            this.AdjustmentValueChanged();
        }

        protected override String GetAdjustmentValue(String actionParameter) => this._value.ToString();
    }

    // An action with a form: a list, a checkbox the list sets, and a text field that is only
    // enabled while the checkbox is ticked.
    public class SayCommand : ActionEditorCommand
    {
        public SayCommand()
        {
            this.DisplayName = "Say";
            this.GroupName = "Sample";
            this.ActionEditor.AddControlEx(new ActionEditorListbox("mood", "Mood"));
            this.ActionEditor.AddControlEx(new ActionEditorCheckbox("loud", "Loud").SetDefaultValue(false));
            this.ActionEditor.AddControlEx(new ActionEditorTextbox("words", "Words").SetPlaceholder("hello"));
            this.ActionEditor.ListboxItemsRequested += (sender, e) =>
            {
                e.AddItem("happy", "Happy", null);
                e.AddItem("angry", "Angry", null);
                e.SetSelectedItemName("happy");
            };
            this.ActionEditor.ControlValueChanged += (sender, e) =>
            {
                if (e.ControlName == "mood")
                    e.ActionEditorState.SetValue("loud", e.ActionEditorState.GetControlValue("mood") == "angry" ? "true" : "false");
                e.ActionEditorState.SetEnabled("words", e.ActionEditorState.GetControlValue("loud") == "true");
            };
        }

        protected override String GetCommandDisplayName(ActionEditorActionParameters actionParameters) =>
            actionParameters.GetString("mood", "?") + (actionParameters.GetBoolean("loud") ? "!" : "")
            + " " + actionParameters.GetString("words", "");

        protected override Boolean RunCommand(ActionEditorActionParameters actionParameters) => true;
    }
}
