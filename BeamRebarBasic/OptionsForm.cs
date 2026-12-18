using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace BeamRebarBasic
{
    /// <summary>
    /// Hộp thoại nhập thông số - WinForms thuần (có sẵn trong .NET, không kéo thêm thư viện UI nào).
    /// Không dùng data binding, không MVVM để giữ add-in nhỏ và nhanh.
    /// Bố cục theo TCVN 5574:2018 chương 10: lớp dọc 1..3 (trên/dưới), thép đai chia vùng, Bảng 19.
    /// </summary>
    internal sealed class OptionsForm : Form
    {
        private sealed class ScopeItem
        {
            public readonly BarScope Scope;
            public readonly string Text;

            public ScopeItem(BarScope scope, string text)
            {
                Scope = scope;
                Text = text;
            }

            public override string ToString()
            {
                return Text;
            }
        }

        private readonly List<BarTypeItem> _barTypes;

        private readonly ComboBox _cboTop1 = new ComboBox();
        private readonly ComboBox _cboTop2 = new ComboBox();
        private readonly ComboBox _cboTop3 = new ComboBox();
        private readonly ComboBox _cboBot1 = new ComboBox();
        private readonly ComboBox _cboBot2 = new ComboBox();
        private readonly ComboBox _cboBot3 = new ComboBox();

        private readonly NumericUpDown _nudTop1 = MakeNud(1, 20, 1);
        private readonly NumericUpDown _nudTop2 = MakeNud(0, 20, 1);
        private readonly NumericUpDown _nudTop3 = MakeNud(0, 20, 1);
        private readonly NumericUpDown _nudBot1 = MakeNud(1, 30, 1);
        private readonly NumericUpDown _nudBot2 = MakeNud(0, 30, 1);
        private readonly NumericUpDown _nudBot3 = MakeNud(0, 30, 1);

        private readonly ComboBox _cboTop2Scope = new ComboBox();
        private readonly ComboBox _cboTop3Scope = new ComboBox();
        private readonly ComboBox _cboBot2Scope = new ComboBox();
        private readonly ComboBox _cboBot3Scope = new ComboBox();

        private readonly ComboBox _cboStir = new ComboBox();
        private readonly NumericUpDown _nudStirDense = MakeNud(0, 1000, 10);
        private readonly NumericUpDown _nudStirMid = MakeNud(0, 1000, 10);
        private readonly NumericUpDown _nudZoneLen = MakeNud(0, 20000, 50);
        private readonly CheckBox _chkHighStrength = new CheckBox();

        private readonly CheckBox _chkAutoCover = new CheckBox();
        private readonly NumericUpDown _nudCover = MakeNud(10, 100, 5);
        private readonly ComboBox _cboCoverCond = new ComboBox();

        private readonly CheckBox _chkSideBars = new CheckBox();
        private readonly CheckBox _chkBendAnchorage = new CheckBox();
        private readonly CheckBox _chkMergeCollinear = new CheckBox();
        private readonly CheckBox _chkColumnRebar = new CheckBox();
        private readonly CheckBox _chkReplaceOld = new CheckBox();
        private readonly CheckBox _chkFastView = new CheckBox();

        private readonly CrossSectionPreview _preview = new CrossSectionPreview();
        private readonly double _bMm;
        private readonly double _hMm;
        private readonly double _hostCoverMm;

        public RebarOptions Result { get; private set; }

        public OptionsForm(int beamCount, List<BarTypeItem> barTypes, RebarOptions current,
            double bMm, double hMm, double hostCoverMm)
        {
            _barTypes = barTypes;
            _bMm = bMm;
            _hMm = hMm;
            _hostCoverMm = hostCoverMm;

            Text = "Thép dầm theo TCVN 5574:2018";
            Font = new Font("Segoe UI", 9F);
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(1004, 676);

            Controls.Add(new Label
            {
                Bounds = new Rectangle(14, 10, 620, 18),
                Text = "Đã chọn " + beamCount + " dầm. Cấu tạo theo TCVN 5574:2018 (chương 10 – Yêu cầu cấu tạo)."
            });

            BuildLongGroup(true, 34, "Thép dọc lớp trên", current,
                _cboTop1, _nudTop1, current.TopDiaMm, current.TopCount,
                _cboTop2, _nudTop2, _cboTop2Scope, current.Top2DiaMm, current.Top2Count, current.Top2Scope,
                _cboTop3, _nudTop3, _cboTop3Scope, current.Top3DiaMm, current.Top3Count, current.Top3Scope, true);

            BuildLongGroup(false, 166, "Thép dọc lớp dưới", current,
                _cboBot1, _nudBot1, current.BotDiaMm, current.BotCount,
                _cboBot2, _nudBot2, _cboBot2Scope, current.Bot2DiaMm, current.Bot2Count, current.Bot2Scope,
                _cboBot3, _nudBot3, _cboBot3Scope, current.Bot3DiaMm, current.Bot3Count, current.Bot3Scope, false);

            // ----- Thép đai -----
            var gbStir = new GroupBox { Text = "Thép đai – chia vùng theo TCVN 5574:2018 (10.3.4.3)", Bounds = new Rectangle(12, 298, 624, 112) };
            gbStir.Controls.Add(MakeLabel("Đường kính đai:", 14, 24, 120));
            AddCombo(gbStir, _cboStir, 140, 20, 150, current.StirrupDiaMm);

            _chkHighStrength.Text = "Bê tông cấp B70–B100 (giới hạn 250/400 mm)";
            _chkHighStrength.Bounds = new Rectangle(320, 21, 290, 22);
            _chkHighStrength.Checked = current.HighStrengthConcrete;
            gbStir.Controls.Add(_chkHighStrength);

            gbStir.Controls.Add(MakeLabel("Bước vùng gối (mm):", 14, 54, 132));
            _nudStirDense.Bounds = new Rectangle(148, 50, 70, 23);
            _nudStirDense.Value = Clamp((decimal)current.StirrupDenseMm, _nudStirDense);
            gbStir.Controls.Add(_nudStirDense);

            gbStir.Controls.Add(MakeLabel("Bước giữa nhịp (mm):", 242, 54, 132));
            _nudStirMid.Bounds = new Rectangle(376, 50, 70, 23);
            _nudStirMid.Value = Clamp((decimal)current.StirrupMidMm, _nudStirMid);
            gbStir.Controls.Add(_nudStirMid);
            gbStir.Controls.Add(MakeLabel("0 = tự động theo TCVN", 452, 54, 165));

            gbStir.Controls.Add(MakeLabel("Chiều dài vùng gối (mm):", 14, 82, 170));
            _nudZoneLen.Bounds = new Rectangle(190, 78, 70, 23);
            _nudZoneLen.Value = Clamp((decimal)current.ZoneLenMm, _nudZoneLen);
            gbStir.Controls.Add(_nudZoneLen);
            gbStir.Controls.Add(MakeLabel("0 = L/4 (≥ 500 mm) và ≤ L/3", 268, 82, 300));
            Controls.Add(gbStir);

            // ----- Lớp bảo vệ -----
            var gbCover = new GroupBox { Text = "Lớp bảo vệ – Bảng 19 (10.3.1.2)", Bounds = new Rectangle(12, 416, 624, 86) };
            _chkAutoCover.Text = "Tự lấy từ Cover Type chung của cấu kiện (nếu có)";
            _chkAutoCover.Bounds = new Rectangle(16, 22, 318, 22);
            _chkAutoCover.Checked = current.AutoCover;
            _chkAutoCover.CheckedChanged += (s, e) => _nudCover.Enabled = !_chkAutoCover.Checked;
            gbCover.Controls.Add(_chkAutoCover);

            gbCover.Controls.Add(MakeLabel("Điều kiện làm việc:", 342, 24, 126));
            _cboCoverCond.DropDownStyle = ComboBoxStyle.DropDownList;
            _cboCoverCond.Bounds = new Rectangle(470, 20, 144, 24);
            _cboCoverCond.Items.AddRange(new object[]
            {
                "1 – Trong nhà khô (≥20)",
                "2 – Trong nhà ẩm >75% (≥25)",
                "3 – Ngoài trời (≥30)",
                "4 – Trong đất/móng (≥40)"
            });
            int ci = current.CoverCondition - 1;
            if (ci < 0 || ci > 3) ci = 0;
            _cboCoverCond.SelectedIndex = ci;
            gbCover.Controls.Add(_cboCoverCond);

            gbCover.Controls.Add(MakeLabel("Lớp bảo vệ nhập tay (mm):", 14, 52, 172));
            _nudCover.Bounds = new Rectangle(190, 48, 70, 23);
            _nudCover.Value = Clamp((decimal)current.CoverMm, _nudCover);
            _nudCover.Enabled = !current.AutoCover;
            gbCover.Controls.Add(_nudCover);
            gbCover.Controls.Add(MakeLabel("≥ Ø thanh lớn nhất và ≥ 10 mm", 270, 52, 280));
            Controls.Add(gbCover);

            // ----- Tùy chọn -----
            _chkSideBars.Text = "Thêm thép cấu tạo mặt bên khi chiều cao dầm > 700 mm (10.4.13)";
            _chkSideBars.Bounds = new Rectangle(16, 506, 620, 22);
            _chkSideBars.Checked = current.SideBars;
            Controls.Add(_chkSideBars);

            _chkBendAnchorage.Text = "Bẻ neo 90° ở đầu thanh dọc (chiều dài neo ≥ 15d và ≥ 200 mm – 10.3.5.5)";
            _chkBendAnchorage.Bounds = new Rectangle(16, 528, 620, 22);
            _chkBendAnchorage.Checked = current.BendAnchorage;
            Controls.Add(_chkBendAnchorage);

            _chkMergeCollinear.Text = "Nối thanh dọc liên tục qua các dầm thẳng hàng, cùng cao độ và tiết diện";
            _chkMergeCollinear.Bounds = new Rectangle(16, 550, 620, 22);
            _chkMergeCollinear.Checked = current.MergeCollinear;
            Controls.Add(_chkMergeCollinear);

            _chkColumnRebar.Text = "Vẽ thép cột sơ bộ (4 thanh góc + đai) tại gối để thép dọc dầm neo vào cột";
            _chkColumnRebar.Bounds = new Rectangle(16, 572, 620, 22);
            _chkColumnRebar.Checked = current.ColumnRebar;
            Controls.Add(_chkColumnRebar);

            _chkReplaceOld.Text = "Xóa thép cũ do add-in này tạo trên dầm/cột liên quan (tránh trùng khi chạy lại)";
            _chkReplaceOld.Bounds = new Rectangle(16, 594, 620, 22);
            _chkReplaceOld.Checked = current.ReplaceOld;
            Controls.Add(_chkReplaceOld);

            _chkFastView.Text = "Giảm lag: tắt hiện rõ (unobscured) ở các 3D view khác";
            _chkFastView.Bounds = new Rectangle(16, 616, 620, 22);
            _chkFastView.Checked = current.HideInOther3DViews;
            Controls.Add(_chkFastView);

            // ----- Xem trước mặt cắt ngang -----
            var gbPreview = new GroupBox
            {
                Text = "Xem trước mặt cắt ngang",
                Bounds = new Rectangle(650, 34, 338, 636)
            };
            _preview.Bounds = new Rectangle(8, 18, 320, 612);
            gbPreview.Controls.Add(_preview);
            Controls.Add(gbPreview);

            var btnOk = new Button { Text = "Tạo thép", Bounds = new Rectangle(434, 640, 100, 30) };
            btnOk.Click += OnOk;
            AcceptButton = btnOk;
            Controls.Add(btnOk);

            var btnCancel = new Button
            {
                Text = "Hủy",
                Bounds = new Rectangle(542, 640, 94, 30),
                DialogResult = DialogResult.Cancel
            };
            CancelButton = btnCancel;
            Controls.Add(btnCancel);

            HookPreviewEvents();
        }

        private void BuildLongGroup(
            bool isTop, int y, string title, RebarOptions current,
            ComboBox cbo1, NumericUpDown nud1, double dia1, int count1,
            ComboBox cbo2, NumericUpDown nud2, ComboBox scope2, double dia2, int count2, BarScope scopeVal2,
            ComboBox cbo3, NumericUpDown nud3, ComboBox scope3, double dia3, int count3, BarScope scopeVal3,
            bool topScopes)
        {
            var gb = new GroupBox { Text = title, Bounds = new Rectangle(12, y, 624, 126) };

            gb.Controls.Add(MakeLabel("Đường kính", 150, 18, 120));
            gb.Controls.Add(MakeLabel("Số thanh", 312, 18, 60));
            gb.Controls.Add(MakeLabel("Phạm vi", 388, 18, 120));

            // Lớp 1
            gb.Controls.Add(MakeLabel(isTop ? "Lớp 1 (sát mặt trên)" : "Lớp 1 (sát mặt dưới)", 14, 40, 136));
            AddCombo(gb, cbo1, 150, 36, 150, dia1);
            nud1.Bounds = new Rectangle(312, 36, 56, 23);
            nud1.Value = Clamp(count1, nud1);
            gb.Controls.Add(nud1);
            gb.Controls.Add(MakeLabel("Suốt dầm", 388, 40, 120));

            // Lớp 2
            gb.Controls.Add(MakeLabel("Lớp 2", 14, 68, 100));
            AddCombo(gb, cbo2, 150, 64, 150, dia2);
            nud2.Bounds = new Rectangle(312, 64, 56, 23);
            nud2.Value = Clamp(count2, nud2);
            gb.Controls.Add(nud2);
            AddScopeCombo(gb, scope2, 388, 64, 200, topScopes, scopeVal2);

            // Lớp 3
            gb.Controls.Add(MakeLabel("Lớp 3", 14, 96, 100));
            AddCombo(gb, cbo3, 150, 92, 150, dia3);
            nud3.Bounds = new Rectangle(312, 92, 56, 23);
            nud3.Value = Clamp(count3, nud3);
            gb.Controls.Add(nud3);
            AddScopeCombo(gb, scope3, 388, 92, 200, topScopes, scopeVal3);

            Controls.Add(gb);
        }

        private void AddScopeCombo(Control parent, ComboBox cbo, int x, int y, int width, bool topScopes, BarScope current)
        {
            cbo.DropDownStyle = ComboBoxStyle.DropDownList;
            cbo.Bounds = new Rectangle(x, y, width, 24);
            cbo.Items.Clear();
            if (topScopes)
            {
                cbo.Items.Add(new ScopeItem(BarScope.FullSpan, "Suốt dầm"));
                cbo.Items.Add(new ScopeItem(BarScope.EndZones, "Vùng gối (2 đầu dầm)"));
            }
            else
            {
                cbo.Items.Add(new ScopeItem(BarScope.FullSpan, "Suốt dầm"));
                cbo.Items.Add(new ScopeItem(BarScope.MidSpan, "Giữa nhịp"));
            }
            BarScope want = current;
            if (topScopes && want != BarScope.FullSpan) want = BarScope.EndZones;
            if (!topScopes && want != BarScope.FullSpan) want = BarScope.MidSpan;
            for (int i = 0; i < cbo.Items.Count; i++)
            {
                if (((ScopeItem)cbo.Items[i]).Scope == want)
                {
                    cbo.SelectedIndex = i;
                    break;
                }
            }
            if (cbo.SelectedIndex < 0) cbo.SelectedIndex = 0;
            parent.Controls.Add(cbo);
        }

        private void OnOk(object sender, EventArgs e)
        {
            RebarOptions o = ReadOptions();
            if (o == null)
            {
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }
            Result = o;
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>Đọc thông số từ các control (dùng chung cho nút Tạo thép và hình xem trước).</summary>
        private RebarOptions ReadOptions()
        {
            if (_cboTop1.SelectedItem == null || _cboBot1.SelectedItem == null || _cboStir.SelectedItem == null)
            {
                return null;
            }

            return new RebarOptions
            {
                TopDiaMm = ((BarTypeItem)_cboTop1.SelectedItem).DiaMm,
                TopCount = (int)_nudTop1.Value,
                Top2DiaMm = ((BarTypeItem)_cboTop2.SelectedItem).DiaMm,
                Top2Count = (int)_nudTop2.Value,
                Top2Scope = ScopeOf(_cboTop2Scope, BarScope.EndZones),
                Top3DiaMm = ((BarTypeItem)_cboTop3.SelectedItem).DiaMm,
                Top3Count = (int)_nudTop3.Value,
                Top3Scope = ScopeOf(_cboTop3Scope, BarScope.EndZones),

                BotDiaMm = ((BarTypeItem)_cboBot1.SelectedItem).DiaMm,
                BotCount = (int)_nudBot1.Value,
                Bot2DiaMm = ((BarTypeItem)_cboBot2.SelectedItem).DiaMm,
                Bot2Count = (int)_nudBot2.Value,
                Bot2Scope = ScopeOf(_cboBot2Scope, BarScope.MidSpan),
                Bot3DiaMm = ((BarTypeItem)_cboBot3.SelectedItem).DiaMm,
                Bot3Count = (int)_nudBot3.Value,
                Bot3Scope = ScopeOf(_cboBot3Scope, BarScope.MidSpan),

                StirrupDiaMm = ((BarTypeItem)_cboStir.SelectedItem).DiaMm,
                StirrupDenseMm = (double)_nudStirDense.Value,
                StirrupMidMm = (double)_nudStirMid.Value,
                ZoneLenMm = (double)_nudZoneLen.Value,
                HighStrengthConcrete = _chkHighStrength.Checked,

                AutoCover = _chkAutoCover.Checked,
                CoverMm = (double)_nudCover.Value,
                CoverCondition = _cboCoverCond.SelectedIndex + 1,

                SideBars = _chkSideBars.Checked,
                BendAnchorage = _chkBendAnchorage.Checked,
                MergeCollinear = _chkMergeCollinear.Checked,
                ColumnRebar = _chkColumnRebar.Checked,
                ReplaceOld = _chkReplaceOld.Checked,
                HideInOther3DViews = _chkFastView.Checked
            };
        }

        private static BarScope ScopeOf(ComboBox cbo, BarScope fallback)
        {
            var item = cbo.SelectedItem as ScopeItem;
            return item != null ? item.Scope : fallback;
        }

        private void HookPreviewEvents()
        {
            EventHandler h = (s, e) => RefreshPreview();

            ComboBox[] combos =
            {
                _cboTop1, _cboTop2, _cboTop3, _cboBot1, _cboBot2, _cboBot3,
                _cboTop2Scope, _cboTop3Scope, _cboBot2Scope, _cboBot3Scope,
                _cboStir, _cboCoverCond
            };
            for (int i = 0; i < combos.Length; i++) combos[i].SelectedIndexChanged += h;

            NumericUpDown[] nuds =
            {
                _nudTop1, _nudTop2, _nudTop3, _nudBot1, _nudBot2, _nudBot3,
                _nudStirDense, _nudStirMid, _nudZoneLen, _nudCover
            };
            for (int i = 0; i < nuds.Length; i++) nuds[i].ValueChanged += h;

            CheckBox[] checks =
            {
                _chkHighStrength, _chkAutoCover, _chkSideBars, _chkBendAnchorage, _chkMergeCollinear, _chkColumnRebar
            };
            for (int i = 0; i < checks.Length; i++) checks[i].CheckedChanged += h;

            RefreshPreview();
        }

        private void RefreshPreview()
        {
            if (_preview == null) return;
            _preview.SetData(ReadOptions() ?? new RebarOptions(), _bMm, _hMm, _hostCoverMm);
        }

        private void AddCombo(Control parent, ComboBox cbo, int x, int y, int width, double diaMm)
        {
            cbo.DropDownStyle = ComboBoxStyle.DropDownList;
            cbo.Bounds = new Rectangle(x, y, width, 24);
            cbo.Items.Clear();
            for (int i = 0; i < _barTypes.Count; i++) cbo.Items.Add(_barTypes[i]);
            cbo.SelectedIndex = _barTypes.IndexOf(BarTypeCatalog.FindNearest(_barTypes, diaMm));
            if (cbo.SelectedIndex < 0) cbo.SelectedIndex = 0;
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
