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
}
