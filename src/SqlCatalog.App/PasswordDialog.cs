// ============================================================
//  PasswordDialog.cs
//
//  Asks for a password twice (hidden, with a Show box), and who on this
//  machine may read it: only this Windows user (normal) or every user
//  of this machine (for an app that runs under another account, e.g. a
//  web site's app pool).
//
//  Also PassphraseDialog, for exporting / importing passwords.
//
//  2026-12-04  LDB/Claude - Original
// ============================================================

namespace SqlCatalog.App;

internal sealed class PasswordDialog : Form
{
    private readonly TextBox _pw1 = new() { Width = 360, UseSystemPasswordChar = true };
    private readonly TextBox _pw2 = new() { Width = 360, UseSystemPasswordChar = true };
    private readonly CheckBox _show = new() { Text = "Show what I type", AutoSize = true };
    private readonly RadioButton _user = new() { Text = "Only me (this Windows user) -- normal", AutoSize = true, Checked = true };
    private readonly RadioButton _machine = new() { Text = "Every user of this machine (for apps that run under another account)", AutoSize = true };

    private PasswordDialog(string title, string name, SecretScope scope)
    {
        Ui.Dialog(this, title, 560, 360);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        _machine.Checked = scope == SecretScope.LocalMachine;

        var p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(14), WrapContents = false };
        p.Controls.Add(new Label { Text = $"Password name: {name}", AutoSize = true, Font = Ui.Bold });
        p.Controls.Add(new Label { Text = "Password:", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
        p.Controls.Add(_pw1);
        p.Controls.Add(new Label { Text = "Type it again:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
        p.Controls.Add(_pw2);
        p.Controls.Add(_show);
        p.Controls.Add(new Label { Text = "Who may read it on this machine:", AutoSize = true, Padding = new Padding(0, 10, 0, 0) });
        p.Controls.Add(_user);
        p.Controls.Add(_machine);
        Controls.Add(p);
        Controls.Add(Ui.OkCancel(this, onOk: () =>
        {
            if (_pw1.Text.Length == 0) { Ui.Error(this, "Type the password."); return false; }
            if (_pw1.Text != _pw2.Text) { Ui.Error(this, "The two passwords are different. Type them again."); _pw2.SelectAll(); _pw2.Focus(); return false; }
            return true;
        }));

        _show.CheckedChanged += (_, _) => { _pw1.UseSystemPasswordChar = _pw2.UseSystemPasswordChar = !_show.Checked; };
        Shown += (_, _) => _pw1.Focus();
    }

    public static (string Password, SecretScope Scope)? Ask(IWin32Window owner, string title, string name, SecretScope scope)
    {
        using var f = new PasswordDialog(title, name, scope);
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        return (f._pw1.Text, f._machine.Checked ? SecretScope.LocalMachine : SecretScope.CurrentUser);
    }
}

internal sealed class PassphraseDialog : Form
{
    private readonly TextBox _p1 = new() { Width = 380, UseSystemPasswordChar = true };
    private readonly TextBox _p2 = new() { Width = 380, UseSystemPasswordChar = true };
    private readonly CheckBox _show = new() { Text = "Show what I type", AutoSize = true };

    private PassphraseDialog(bool twice, string explain)
    {
        Ui.Dialog(this, twice ? "Export passwords - passphrase" : "Import passwords - passphrase", 560, twice ? 330 : 260);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;

        var p = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(14), WrapContents = false };
        p.Controls.Add(new Label { Text = explain, AutoSize = true, MaximumSize = new Size(510, 0) });
        p.Controls.Add(new Label { Text = "Passphrase:", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
        p.Controls.Add(_p1);
        if (twice)
        {
            p.Controls.Add(new Label { Text = "Type it again:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) });
            p.Controls.Add(_p2);
        }
        p.Controls.Add(_show);
        Controls.Add(p);
        Controls.Add(Ui.OkCancel(this, onOk: () =>
        {
            if (_p1.Text.Length < (twice ? SecretBundle.MinPassphraseLength : 1))
            {
                Ui.Error(this, $"The passphrase must be at least {SecretBundle.MinPassphraseLength} characters.");
                return false;
            }
            if (twice && _p1.Text != _p2.Text) { Ui.Error(this, "The two passphrases are different."); return false; }
            return true;
        }));
        _show.CheckedChanged += (_, _) => { _p1.UseSystemPasswordChar = _p2.UseSystemPasswordChar = !_show.Checked; };
        Shown += (_, _) => _p1.Focus();
    }

    /// <summary>Asks for a passphrase (twice when exporting). Null = cancelled.</summary>
    public static string? Ask(IWin32Window owner, bool twice, string explain)
    {
        using var f = new PassphraseDialog(twice, explain);
        return f.ShowDialog(owner) == DialogResult.OK ? f._p1.Text : null;
    }
}
