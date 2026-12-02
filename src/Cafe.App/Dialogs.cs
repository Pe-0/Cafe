using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Cafe.Core;

namespace Cafe.App;

public sealed class Field
{
    public string Key, Label, Def, Kind;
    public string[] Options;
    public Field(string key, string label, string def = "", string kind = "text", params string[] options)
    { Key = key; Label = label; Def = def ?? ""; Kind = kind; Options = options ?? new string[0]; }
}

/// <summary>Generic labelled-input dialog; returns null when cancelled.</summary>
public sealed class InputForm : Form
{
    public Dictionary<string, string> Values;

    public InputForm(string title, params Field[] fields)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        Width = 420;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        RightToLeft = Lang.IsAr ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = Lang.IsAr;

        var lay = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true, Padding = new Padding(14) };
        var boxes = new Dictionary<string, Control>();
        foreach (var f in fields)
        {
            lay.Controls.Add(new Label { Text = f.Label, AutoSize = true });
            Control inp;
            if (f.Kind == "combo")
            {
                var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340 };
                c.Items.AddRange(f.Options);
                var idx = Array.IndexOf(f.Options, f.Def);
                c.SelectedIndex = idx >= 0 ? idx : (c.Items.Count > 0 ? 0 : -1);
                inp = c;
            }
            else
            {
                inp = new TextBox { Width = 340, Text = f.Def, UseSystemPasswordChar = f.Kind == "password" };
            }
            boxes[f.Key] = inp;
            lay.Controls.Add(inp);
        }
        var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        var ok = new Button { Text = Lang.T("ok"), Width = 100, Height = 32 };
        var cancel = new Button { Text = Lang.T("cancel"), Width = 100, Height = 32, DialogResult = DialogResult.Cancel };
        ok.Click += (s, e) =>
        {
            foreach (var f in fields)
                if (f.Kind == "number" && Num(((TextBox)boxes[f.Key]).Text, out _) == false && ((TextBox)boxes[f.Key]).Text.Trim().Length > 0)
                { MessageBox.Show(this, Lang.T("bad_input"), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            Values = new Dictionary<string, string>();
            foreach (var f in fields)
                Values[f.Key] = boxes[f.Key] is ComboBox cb ? Convert.ToString(cb.SelectedItem) ?? "" : ((TextBox)boxes[f.Key]).Text.Trim();
            DialogResult = DialogResult.OK;
            Close();
        };
        row.Controls.Add(ok); row.Controls.Add(cancel);
        lay.Controls.Add(row);
        Controls.Add(lay);
        AcceptButton = ok; CancelButton = cancel;
    }

    public static Dictionary<string, string> Ask(IWin32Window owner, string title, params Field[] fields)
    {
        using var f = new InputForm(title, fields);
        return f.ShowDialog(owner) == DialogResult.OK ? f.Values : null;
    }

    public static bool Num(string s, out double v) =>
        double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
        || double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out v);
}

/// <summary>Edits the ingredient list of one product.</summary>
public sealed class RecipeEditor : Form
{
    public List<RecipeLine> Lines;
    readonly DataTable ings;
    readonly ListBox list = new ListBox { Dock = DockStyle.Fill };
    readonly ComboBox ing = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    readonly TextBox qty = new TextBox { Width = 90, Text = "1" };

    public RecipeEditor(CafeService svc, User u, long productId)
    {
        Text = Lang.T("edit_recipe");
        Width = 460; Height = 420;
        StartPosition = FormStartPosition.CenterParent;
        RightToLeft = Lang.IsAr ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = Lang.IsAr;
        Lines = productId > 0 ? svc.RecipeOf(u, productId) : new List<RecipeLine>();
        ings = svc.Ingredients(u);
        foreach (DataRow r in ings.Rows) ing.Items.Add(new IngItem { Id = Convert.ToInt64(r["id"]), Label = r["name"] + " (" + r["unit"] + ")" });
        if (ing.Items.Count > 0) ing.SelectedIndex = 0;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(8, 6, 8, 2), WrapContents = false };
        var add = new Button { Text = Lang.T("add_line"), Width = 120, Height = 30 };
        add.Click += (s, e) =>
        {
            if (ing.SelectedItem is not IngItem it || !InputForm.Num(qty.Text, out var q) || q <= 0) return;
            var ex = Lines.FirstOrDefault(l => l.IngredientId == it.Id);
            if (ex != null) ex.Qty = q; else Lines.Add(new RecipeLine { IngredientId = it.Id, Qty = q });
            Redraw();
        };
        var del = new Button { Text = Lang.T("remove"), Width = 90, Height = 30 };
        del.Click += (s, e) =>
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < Lines.Count) { Lines.RemoveAt(list.SelectedIndex); Redraw(); }
        };
        bar.Controls.Add(ing); bar.Controls.Add(qty); bar.Controls.Add(add); bar.Controls.Add(del);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(8, 6, 8, 6) };
        var ok = new Button { Text = Lang.T("ok"), Width = 100, Height = 32 };
        ok.Click += (s, e) => { DialogResult = DialogResult.OK; Close(); };
        var cancel = new Button { Text = Lang.T("cancel"), Width = 100, Height = 32, DialogResult = DialogResult.Cancel };
        bottom.Controls.Add(ok); bottom.Controls.Add(cancel);

        Controls.Add(list); Controls.Add(bar); Controls.Add(bottom);
        AcceptButton = ok; CancelButton = cancel;
        Redraw();
    }

    sealed class IngItem { public long Id; public string Label; public override string ToString() => Label; }

    void Redraw()
    {
        list.Items.Clear();
        foreach (var l in Lines)
        {
            string nm = l.IngredientId.ToString(CultureInfo.InvariantCulture);
            foreach (DataRow r in ings.Rows) if (Convert.ToInt64(r["id"]) == l.IngredientId) { nm = r["name"] + " (" + r["unit"] + ")"; break; }
            list.Items.Add(nm + "  ×  " + l.Qty.ToString("0.###", CultureInfo.InvariantCulture));
        }
    }
}
