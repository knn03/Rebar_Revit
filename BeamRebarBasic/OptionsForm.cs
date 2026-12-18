using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BeamRebarBasic
{
    /// <summary>
    /// Hộp thoại nhập thông số - WinForms thuần (có sẵn trong .NET, không kéo thêm thư viện UI nào).
    /// Không dùng data binding, không MVVM để giữ add-in nhỏ và nhanh.
    /// </summary>
    internal sealed class OptionsForm : Form
    {
        private readonly List<BarTypeItem> _barTypes;
        private readonly ComboBox _cboTop = new ComboBox();
        private readonly ComboBox _cboBot = new ComboBox();
        private readonly ComboBox _cboStir = new ComboBox();
        private readonly NumericUpDown _nudTopCount = MakeNud(2, 20, 1);
        private readonly NumericUpDown _nudBotCount = MakeNud(2, 30, 1);
        private readonly NumericUpDown _nudStirSpacing = MakeNud(30, 2000, 10);
        private readonly NumericUpDown _nudCover = MakeNud(10, 100, 5);
        private readonly CheckBox _chkAutoCover = new CheckBox();
        private readonly CheckBox _chkReplaceOld = new CheckBox();
        private readonly CheckBox _chkFastView = new CheckBox();

        public RebarOptions Result { get; private set; }

        public OptionsForm(int beamCount, List<BarTypeItem> barTypes, RebarOptions current)
        {
            _barTypes = barTypes;

            Text = "Thép dầm cơ bản";
            Font = new Font("Segoe UI", 9F);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(500, 462);

            Controls.Add(new Label
            {
                Bounds = new Rectangle(14, 12, 472, 20),
                Text = "Đã chọn " + beamCount + " dầm. Mỗi dầm tạo 3 bộ thép: lớp trên, lớp dưới, thép đai."
            });

            // ----- Thép dọc -----
            var gbLong = new GroupBox { Text = "Thép dọc", Bounds = new Rectangle(12, 40, 476, 110) };
            gbLong.Controls.Add(MakeLabel("Lớp trên:", 14, 30, 120));
            AddCombo(gbLong, _cboTop, 140, 26, 205, current.TopDiaMm);
            gbLong.Controls.Add(MakeLabel("Số thanh:", 358, 30, 62));
            _nudTopCount.Bounds = new Rectangle(422, 25, 48, 23);
            _nudTopCount.Value = Clamp(current.TopCount, _nudTopCount);
            gbLong.Controls.Add(_nudTopCount);

            gbLong.Controls.Add(MakeLabel("Lớp dưới:", 14, 72, 120));
            AddCombo(gbLong, _cboBot, 140, 68, 205, current.BotDiaMm);
            gbLong.Controls.Add(MakeLabel("Số thanh:", 358, 72, 62));
            _nudBotCount.Bounds = new Rectangle(422, 67, 48, 23);
            _nudBotCount.Value = Clamp(current.BotCount, _nudBotCount);
            gbLong.Controls.Add(_nudBotCount);
            Controls.Add(gbLong);

            // ----- Thép đai -----
            var gbStir = new GroupBox { Text = "Thép đai", Bounds = new Rectangle(12, 158, 476, 108) };
            gbStir.Controls.Add(MakeLabel("Đường kính:", 14, 30, 120));
            AddCombo(gbStir, _cboStir, 140, 26, 205, current.StirrupDiaMm);
            gbStir.Controls.Add(MakeLabel("Khoảng cách (mm):", 14, 72, 124));
            _nudStirSpacing.Bounds = new Rectangle(140, 67, 90, 23);
            _nudStirSpacing.Value = Clamp((decimal)current.StirrupSpacingMm, _nudStirSpacing);
            gbStir.Controls.Add(_nudStirSpacing);
            Controls.Add(gbStir);

            // ----- Lớp bảo vệ -----
            var gbCover = new GroupBox { Text = "Lớp bảo vệ", Bounds = new Rectangle(12, 274, 476, 62) };
            _chkAutoCover.Text = "Tự lấy từ Cover Type chung của cấu kiện (nếu có)";
            _chkAutoCover.Bounds = new Rectangle(16, 25, 340, 22);
            _chkAutoCover.Checked = current.AutoCover;
            _chkAutoCover.CheckedChanged += (s, e) => _nudCover.Enabled = !_chkAutoCover.Checked;
            gbCover.Controls.Add(_chkAutoCover);
            _nudCover.Bounds = new Rectangle(362, 22, 64, 23);
            _nudCover.Value = Clamp((decimal)current.CoverMm, _nudCover);
            _nudCover.Enabled = !current.AutoCover;
            gbCover.Controls.Add(_nudCover);
            gbCover.Controls.Add(MakeLabel("mm", 432, 26, 30));
            Controls.Add(gbCover);

            // ----- Tùy chọn -----
            _chkReplaceOld.Text = "Xóa thép cũ do add-in này tạo trên dầm được chọn (tránh trùng khi chạy lại)";
            _chkReplaceOld.Bounds = new Rectangle(16, 344, 472, 22);
            _chkReplaceOld.Checked = current.ReplaceOld;
            Controls.Add(_chkReplaceOld);

            _chkFastView.Text = "Giảm lag: tắt hiện rõ (unobscured) ở các 3D view khác";
            _chkFastView.Bounds = new Rectangle(16, 370, 472, 22);
            _chkFastView.Checked = current.HideInOther3DViews;
            Controls.Add(_chkFastView);

            var btnOk = new Button { Text = "Tạo thép", Bounds = new Rectangle(288, 414, 96, 30) };
            btnOk.Click += OnOk;
            AcceptButton = btnOk;
            Controls.Add(btnOk);

            var btnCancel = new Button
            {
                Text = "Hủy",
                Bounds = new Rectangle(392, 414, 96, 30),
                DialogResult = DialogResult.Cancel
            };
            CancelButton = btnCancel;
            Controls.Add(btnCancel);
        }

        private void OnOk(object sender, EventArgs e)
        {
            Result = new RebarOptions
            {
                TopDiaMm = ((BarTypeItem)_cboTop.SelectedItem).DiaMm,
                TopCount = (int)_nudTopCount.Value,
                BotDiaMm = ((BarTypeItem)_cboBot.SelectedItem).DiaMm,
                BotCount = (int)_nudBotCount.Value,
                StirrupDiaMm = ((BarTypeItem)_cboStir.SelectedItem).DiaMm,
                StirrupSpacingMm = (double)_nudStirSpacing.Value,
                AutoCover = _chkAutoCover.Checked,
                CoverMm = (double)_nudCover.Value,
                ReplaceOld = _chkReplaceOld.Checked,
                HideInOther3DViews = _chkFastView.Checked
            };
            DialogResult = DialogResult.OK;
            Close();
        }

        private void AddCombo(Control parent, ComboBox cbo, int x, int y, int width, double diaMm)
        {
            cbo.DropDownStyle = ComboBoxStyle.DropDownList;
            cbo.Bounds = new Rectangle(x, y, width, 24);
            cbo.Items.Clear();
            for (int i = 0; i < _barTypes.Count; i++) cbo.Items.Add(_barTypes[i]);
            cbo.SelectedIndex = _barTypes.IndexOf(BarTypeCatalog.FindNearest(_barTypes, diaMm));
            parent.Controls.Add(cbo);
        }

        private static Label MakeLabel(string text, int x, int y, int width)
        {
            return new Label
            {
                Text = text,
                AutoSize = false,
                Bounds = new Rectangle(x, y, width, 20),
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        private static NumericUpDown MakeNud(decimal min, decimal max, decimal increment)
        {
            return new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Increment = increment,
                DecimalPlaces = 0,
                TextAlign = HorizontalAlignment.Right
            };
        }

        private static decimal Clamp(decimal value, NumericUpDown nud)
        {
            if (value < nud.Minimum) return nud.Minimum;
            if (value > nud.Maximum) return nud.Maximum;
            return value;
        }
    }
}
