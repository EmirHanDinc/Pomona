using System;
using System.Collections.Generic;
using System.Windows.Input;
using Pomona.ViewModels;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Pomona.Services
{
    /// <summary>Bildirim alanı simgesi: pencereyi açmadan başlatma, kapatma ve bildirimler.</summary>
    public sealed class TrayIcon : IDisposable
    {
        private readonly Forms.NotifyIcon icon = new();
        private readonly Forms.ContextMenuStrip menu = new()
        {
            ShowImageMargin = false,
            Renderer = new Forms.ToolStripProfessionalRenderer(new DarkColors()) { RoundedEdges = false },
            BackColor = DarkColors.Back
        };

        public TrayIcon(
            Func<IEnumerable<VirtualMachineViewModel>> machines,
            ICommand start, ICommand shutdown, ICommand resume, Action show, Action exit)
        {
            icon.Text = "Pomona";
            icon.Icon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
            icon.ContextMenuStrip = menu;
            icon.DoubleClick += (_, _) => show();
            icon.BalloonTipClicked += (_, _) => show();

            menu.Opening += (_, e) =>
            {
                menu.Items.Clear();
                Add(L.T("Pomona'yı Aç"), show);

                foreach (VirtualMachineViewModel machine in machines())
                {
                    if (machine.CanStart)
                        Add(L.F("Başlat: {0}", machine.Name), () => start.Execute(machine));
                    else if (machine.CanResume)
                        Add(L.F("Devam ettir: {0}", machine.Name), () => resume.Execute(machine));
                    else if (machine.CanStop)
                        Add(L.F("Kapat: {0}", machine.Name), () => shutdown.Execute(machine));
                }

                menu.Items.Add(new Forms.ToolStripSeparator());
                Add(L.T("Çıkış"), exit);
                e.Cancel = false;
            };

            // Boş menü hiç açılmaz; Opening'de yeniden doldurulacak olsa da bir öğe gerekir.
            Add(L.T("Pomona'yı Aç"), show);
            icon.Visible = true;
        }

        public void Notify(string title, string text) =>
            icon.ShowBalloonTip(5000, title, text, Forms.ToolTipIcon.Info);

        public void Dispose()
        {
            icon.Visible = false;
            icon.Dispose();
            menu.Dispose();
        }

        private void Add(string text, Action action)
        {
            var item = new Forms.ToolStripMenuItem(text) { ForeColor = Drawing.Color.White };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        private sealed class DarkColors : Forms.ProfessionalColorTable
        {
            public static readonly Drawing.Color Back = Drawing.Color.FromArgb(24, 28, 36);
            private static readonly Drawing.Color Selected = Drawing.Color.FromArgb(44, 52, 68);

            public override Drawing.Color ToolStripDropDownBackground => Back;
            public override Drawing.Color MenuItemSelected => Selected;
            public override Drawing.Color MenuItemBorder => Selected;
            public override Drawing.Color MenuBorder => Selected;
            public override Drawing.Color SeparatorDark => Selected;
        }
    }
}
