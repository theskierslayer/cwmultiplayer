using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("CW Multiplayer installer")]
[assembly: AssemblyProduct("CW Multiplayer")]

namespace CWMultiplayer.Setup
{
    /// <summary>The installer's only window.</summary>
    internal sealed class Program : Form
    {
        private const string FolderArgument = "--folder";

        private readonly TextBox folder = new TextBox { Width = 440, Anchor = AnchorStyles.Left | AnchorStyles.Right };
        private readonly Button browse = new Button { Text = "Browse...", AutoSize = true };
        private readonly CheckBox dotMod = new CheckBox { AutoSize = true };
        private readonly Button install = new Button { Text = "Install or update", AutoSize = true, Padding = new Padding(12, 4, 12, 4) };
        private readonly Button remove = new Button { Text = "Remove", AutoSize = true, Padding = new Padding(12, 4, 12, 4) };
        private readonly ProgressBar bar = new ProgressBar { Width = 540, Height = 18 };
        private readonly TextBox messages = new TextBox
        {
            Multiline = true, ReadOnly = true, Width = 540, Height = 150, ScrollBars = ScrollBars.Vertical,
        };
        private bool busy;
        private bool hasDotMod;

        [STAThread]
        private static void Main(string[] arguments)
        {
            Application.EnableVisualStyles();
            bool chosen = arguments.Length == 2 && arguments[0] == FolderArgument;
            Application.Run(new Program(chosen ? arguments[1] : GameFolder.Find()));
        }

        private Program(string game)
        {
            Text = "CW Multiplayer " + BuildInfo.Version + (BuildInfo.Logging ? " (dev, with logging)" : "");
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            folder.Text = game;
            dotMod.Text = "Also install DotMod 0.4c (downloads about 710 MB from its GitHub page, needs 3 GB)";

            FlowLayoutPanel page = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(16),
            };
            page.Controls.Add(Line("Adds multiplayer and a custom campaign to Cold Waters. Close the game first."));
            page.Controls.Add(Line(game.Length > 0 ? "Cold Waters was found here:"
                : "Cold Waters was not found. Choose the folder that has ColdWaters.exe in it:"));
            page.Controls.Add(Row(folder, browse));
            page.Controls.Add(dotMod);
            page.Controls.Add(Line("You and your friend need the same choice: both with DotMod, or both without."));
            page.Controls.Add(Row(install, remove));
            page.Controls.Add(bar);
            page.Controls.Add(messages);
            Controls.Add(page);

            browse.Click += (sender, e) => Browse();
            install.Click += (sender, e) => Install(dotMod.Checked);
            remove.Click += (sender, e) => Remove();
            folder.TextChanged += (sender, e) => ShowDotMod();
            FormClosing += (sender, e) => e.Cancel = busy; // Stopping half way would leave the game incomplete.
            ShowDotMod();
        }

        private static Label Line(string text)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(540, 0), Margin = new Padding(3, 6, 3, 6) };
        }

        private static FlowLayoutPanel Row(params Control[] controls)
        {
            FlowLayoutPanel row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            row.Controls.AddRange(controls);
            return row;
        }

        private void Browse()
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose the Cold Waters folder";
                dialog.SelectedPath = folder.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    folder.Text = dialog.SelectedPath;
                }
            }
        }

        /// <summary>Ticks the box when DotMod is there already. Clearing it then would do nothing, so it is locked.</summary>
        private void ShowDotMod()
        {
            bool had = hasDotMod;
            hasDotMod = false;
            try
            {
                hasDotMod = GameFolder.IsGame(folder.Text) && NewDotMod(new GameFolder(folder.Text)).Installed;
            }
            catch (Exception)
            {
                // Half a path while the player is typing. Install explains what is wrong with it.
            }
            if (hasDotMod != had)
            {
                dotMod.Checked = hasDotMod;
            }
            dotMod.Enabled = !hasDotMod;
        }

        private void Remove()
        {
            bool canRemove;
            try
            {
                canRemove = NewDotMod(new GameFolder(folder.Text)).CanRemove;
            }
            catch (Exception e)
            {
                Say(e.Message);
                return;
            }
            DialogResult answer = MessageBox.Show(this, canRemove
                ? "Remove the multiplayer mod, with your saved campaign?\n\nYes: also remove DotMod.\nNo: keep DotMod."
                : "Remove the multiplayer mod, with your saved campaign?", Text,
                canRemove ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.OKCancel);
            if (answer != DialogResult.Cancel)
            {
                bool alsoDotMod = answer == DialogResult.Yes;
                Run(game =>
                {
                    NewMod(game, mod => mod.Remove());
                    if (alsoDotMod)
                    {
                        NewDotMod(game).Remove();
                        new SubPack(game, Say).Remove(); // Without DotMod, the player's other mod works as it is.
                    }
                });
            }
        }

        private void Install(bool withDotMod)
        {
            Run(game =>
            {
                if (withDotMod)
                {
                    NewDotMod(game).Install();
                }
                if (NewDotMod(game).Installed)
                {
                    new SubPack(game, Say).Install();
                }
                NewMod(game, mod => mod.Install());
                Say("DONE. Start Cold Waters from Steam and choose Multiplayer in the main menu.");
            });
        }

        private DotMod NewDotMod(GameFolder game)
        {
            return new DotMod(game, DotMod.Current, Say, Advance);
        }

        private void NewMod(GameFolder game, Action<ModFiles> action)
        {
            using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                action(new ModFiles(game, payload, BuildInfo.Logging, Say));
            }
        }

        /// <summary>Works in the background, so that the window keeps answering.</summary>
        private void Run(Action<GameFolder> work)
        {
            string path = folder.Text;
            SetBusy(true);
            Thread worker = new Thread(() =>
            {
                bool needsRights = false;
                try
                {
                    GameFolder game = new GameFolder(path);
                    if (Process.GetProcessesByName("ColdWaters").Length > 0)
                    {
                        throw new SetupException("Cold Waters is running. Close it and try again.");
                    }
                    work(game);
                    Advance(100);
                }
                catch (UnauthorizedAccessException e)
                {
                    needsRights = true;
                    Say("Windows did not allow it: " + e.Message);
                }
                catch (Exception e)
                {
                    Say("STOPPED: " + e.Message);
                }
                Later(() =>
                {
                    SetBusy(false);
                    ShowDotMod();
                    if (needsRights)
                    {
                        OfferRights();
                    }
                });
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void OfferRights()
        {
            if (MessageBox.Show(this, "Windows does not let this program change the game folder. Open it again as administrator?",
                Text, MessageBoxButtons.YesNo) != DialogResult.Yes)
            {
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(Application.ExecutablePath,
                    FolderArgument + " \"" + folder.Text.TrimEnd('\\') + "\"") { Verb = "runas", UseShellExecute = true });
                Close();
            }
            catch (Win32Exception)
            {
                Say("The program was not opened as administrator.");
            }
        }

        private void SetBusy(bool now)
        {
            busy = now;
            install.Enabled = remove.Enabled = browse.Enabled = folder.Enabled = !now;
            if (now)
            {
                dotMod.Enabled = false;
                bar.Value = 0;
                messages.Clear();
            }
        }

        private void Say(string text)
        {
            Later(() => messages.AppendText(text + Environment.NewLine));
        }

        private void Advance(int percent)
        {
            Later(() => bar.Value = percent);
        }

        private void Later(Action action)
        {
            if (IsHandleCreated)
            {
                BeginInvoke(action);
            }
        }
    }
}
