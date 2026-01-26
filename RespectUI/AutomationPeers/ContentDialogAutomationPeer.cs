// Source: https://github.com/lepoco/wpfui
// Original file: src/Wpf.Ui/AutomationPeers/ContentDialogAutomationPeer.cs
// Copied to Framework project: 2026-01-20

using RespectUI.Controls;
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using System.Windows.Automation.Peers;
using System.Windows.Threading;

namespace RespectUI.AutomationPeers
{
    /// <summary>
    /// Automation peer that exposes a <see cref="ContentDialog"/> as a standard modal window
    /// for UI Automation clients.
    /// </summary>
    internal sealed class ContentDialogAutomationPeer : UIElementAutomationPeer, IWindowProvider
    {
        public ContentDialogAutomationPeer(ContentDialog owner) : base(owner)
        {
        }

        bool IWindowProvider.IsModal => true;

        bool IWindowProvider.IsTopmost => true;

        public WindowInteractionState InteractionState
        {
            get
            {
                if (Owner is ContentDialog dialog)
                {
                    if (!dialog.IsLoaded
                        || dialog.Dispatcher.HasShutdownFinished
                        || dialog.Dispatcher.HasShutdownStarted)
                    {
                        return WindowInteractionState.Closing;
                    }
                }

                return WindowInteractionState.Running;
            }
        }

        public bool Maximizable => false;

        public bool Minimizable => false;

        public WindowVisualState VisualState => WindowVisualState.Normal;

        protected override string GetClassNameCore()
        {
            return "Popup";
        }

        protected override string GetNameCore()
        {
            if (Owner is ContentDialog dialog)
            {
                return dialog.Title as string ?? dialog.Title?.ToString() ?? base.GetNameCore();
            }
            return base.GetNameCore();
        }

        protected override AutomationControlType GetAutomationControlTypeCore()
        {
            return AutomationControlType.Window;
        }

        protected override bool IsControlElementCore()
        {
            return true;
        }

        protected override bool IsContentElementCore()
        {
            return true;
        }

        protected override bool IsKeyboardFocusableCore()
        {
            return false;
        }

        protected override bool IsOffscreenCore()
        {
            if (Owner is ContentDialog dialog)
            {
                return !dialog.IsLoaded || !dialog.IsVisible;
            }
            return base.IsOffscreenCore();
        }

        public override object? GetPattern(PatternInterface pattern)
        {
            if (pattern == PatternInterface.Window || pattern == PatternInterface.ScrollItem)
            {
                return this;
            }
            return null;
        }

        void IWindowProvider.Close()
        {
            if (Owner is ContentDialog dialog)
            {
                Dispatcher dispatcher = dialog.Dispatcher;
                if (!dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
                {
                    dispatcher.BeginInvoke(
                        new Action(() => dialog.Hide()),
                        DispatcherPriority.Normal);
                }
                else
                {
                    dialog.Hide();
                }
            }
        }

        void IWindowProvider.SetVisualState(WindowVisualState state)
        {
            // Not supported for this.
        }

        public bool WaitForInputIdle(int milliseconds)
        {
            return true;
        }
    }
}

