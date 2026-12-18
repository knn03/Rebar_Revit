using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace BeamRebarBasic
{
    /// <summary>
    /// Vẽ mặt cắt ngang dầm theo thông số đang nhập trong hộp thoại.
    /// Mục đích: người dùng thấy ngay vị trí lớp thép dọc 1..3, đai, lớp bảo vệ và bước đai thực dùng.
    /// Toàn bộ tính theo mm (khác với engine dùng feet của Revit).
    /// </summary>
    internal sealed class CrossSectionPreview : Control
    {
        private sealed class BarLayer
        {
            public int Index;
            public bool IsTop;
            public double Dia;
            public int Count;
            public BarScope Scope;
            public double Vc;      // cao độ tim lớp so với tâm tiết diện (mm, dương = lên)
        }

        private RebarOptions _opt = new RebarOptions();
        private double _bMm = 220;
        private double _hMm = 400;
        private double _hostCoverMm = 25;

        private static readonly Color ConcreteFill = Color.FromArgb(245, 245, 243);
        private static readonly Color ConcreteEdge = Color.FromArgb(60, 60, 60);
        private static readonly Color StirrupColor = Color.FromArgb(140, 90, 20);
        private static readonly Color TopColor = Color.FromArgb(200, 40, 40);
        private static readonly Color BotColor = Color.FromArgb(30, 90, 180);
        private static readonly Color SideColor = Color.FromArgb(90, 90, 90);
        private static readonly Color DimColor = Color.FromArgb(110, 110, 110);

        public CrossSectionPreview()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.White;
        }

        /// <summary>Cập nhật dữ liệu và vẽ lại (gọi mỗi khi thông số trong hộp thoại thay đổi).</summary>
        public void SetData(RebarOptions opt, double bMm, double hMm, double hostCoverMm)
        {
            _opt = opt ?? new RebarOptions();
            if (bMm > 1) _bMm = bMm;
            if (hMm > 1) _hMm = hMm;
            if (hostCoverMm > 1) _hostCoverMm = hostCoverMm;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);

            using (var titleFont = new Font("Segoe UI", 9.5F, FontStyle.Bold))
            using (var textFont = new Font("Segoe UI", 8.25F))
            using (var smallFont = new Font("Segoe UI", 7.75F))
            {
                g.DrawString("MẶT CẮT NGANG DẦM", titleFont, Brushes.Black, 12, 8);

                // ---------- Giá trị thực dùng (giống engine: tự tăng cover, tự giảm bước đai) ----------
                double ds = Math.Max(_opt.StirrupDiaMm, 1);
                double maxDia = Math.Max(
                    Math.Max(_opt.TopCount > 0 ? _opt.TopDiaMm : 0, _opt.BotCount > 0 ? _opt.BotDiaMm : 0),
                    Math.Max(
                        Math.Max(_opt.Top2Count > 0 ? _opt.Top2DiaMm : 0, _opt.Top3Count > 0 ? _opt.Top3DiaMm : 0),
                        Math.Max(_opt.Bot2Count > 0 ? _opt.Bot2DiaMm : 0, _opt.Bot3Count > 0 ? _opt.Bot3DiaMm : 0)));
                if (maxDia <= 0) maxDia = ds;

                double coverInput = _opt.AutoCover ? _hostCoverMm : _opt.CoverMm;
                double cover = Math.Max(coverInput, Math.Max(Tcvn5574.ToMm(Tcvn5574.MinCover(_opt.CoverCondition)), Math.Max(maxDia, 10)));

                double inset = cover + ds * 0.5;
                double bInner = _bMm - 2 * inset;
                double hInner = _hMm - 2 * inset;
                bool sectionOk = bInner > 2 * ds && hInner > 2 * ds;

                // ---------- Vùng vẽ ----------
                int legendLines = 7;
                int legendH = 14 * legendLines + 6;
                float drawTop = 28;
                float drawH = Math.Max(80, Height - drawTop - legendH - 8);
                var area = new RectangleF(10, drawTop, Width - 20, drawH);
                g.DrawRectangle(Pens.White, area.X, area.Y, area.Width, area.Height);

                if (!sectionOk)
                {
                    using (var errFont = new Font("Segoe UI", 8.5F, FontStyle.Italic))
                    {
                        g.DrawString("Tiết diện quá nhỏ so với lớp bảo vệ + đai.\nKiểm tra lại B, H, lớp bảo vệ.",
                            errFont, Brushes.Firebrick, area.X + 6, area.Y + 20);
                    }
                    return;
                }

                // ---------- Tỷ lệ và khung bê tông ----------
                float leftPad = 42, rightPad = 12, topPad = 10, bottomPad = 30;
                float availW = Math.Max(20, area.Width - leftPad - rightPad);
                float availH = Math.Max(20, area.Height - topPad - bottomPad);
                float scale = Math.Min(availW / (float)_bMm, availH / (float)_hMm);
                float bw = (float)_bMm * scale;
                float bh = (float)_hMm * scale;
                float cx = area.X + leftPad + availW * 0.5f;
                float cy = area.Y + topPad + availH * 0.5f;
                var rect = new RectangleF(cx - bw * 0.5f, cy - bh * 0.5f, bw, bh);

                using (var fill = new SolidBrush(ConcreteFill))
                using (var edge = new Pen(ConcreteEdge, 1.4f))
                {
                    g.FillRectangle(fill, rect);
                    g.DrawRectangle(edge, rect.X, rect.Y, rect.Width, rect.Height);
                }

                // Đường lớp bảo vệ (nét đứt).
                float cv = (float)cover * scale;
                using (var coverPen = new Pen(Color.FromArgb(150, 150, 150), 1f) { DashStyle = DashStyle.Dash })
                {
                    g.DrawRectangle(coverPen, rect.X + cv, rect.Y + cv, rect.Width - 2 * cv, rect.Height - 2 * cv);
                }

                // ---------- Thép đai ----------
                float sx = rect.X + (float)inset * scale;
                float sy = rect.Y + (float)inset * scale;
                float sw = rect.Width - 2 * (float)inset * scale;
                float sh = rect.Height - 2 * (float)inset * scale;
                using (var stirPen = new Pen(StirrupColor, 1.8f))
                {
                    g.DrawRectangle(stirPen, sx, sy, sw, sh);
                }

                // ---------- Thép dọc ----------
                List<BarLayer> top = BuildLayers(true, inset, ds);
                List<BarLayer> bot = BuildLayers(false, inset, ds);

                double u0 = -_bMm * 0.5 + inset + ds * 0.5;
                double u1 = _bMm * 0.5 - inset - ds * 0.5;

                foreach (BarLayer layer in top) DrawLayer(g, rect, scale, layer, u0, u1, true);
                foreach (BarLayer layer in bot) DrawLayer(g, rect, scale, layer, u0, u1, false);

                // ---------- Thép cấu tạo mặt bên (10.4.13) ----------
                bool sideDrawn = false;
                if (_opt.SideBars && _hMm > 700 && top.Count > 0 && bot.Count > 0)
                {
                    double vTop = top[0].Vc;
                    double vBot = bot[0].Vc;
                    double span = vTop - vBot;
                    if (span > 400)
                    {
                        int n = (int)Math.Ceiling(span / 400.0) - 1;
                        if (n >= 1)
                        {
                            sideDrawn = true;
                            double step = span / (n + 1);
                            double sd = Math.Max(top[0].Dia, bot[0].Dia);
                            for (int side = 0; side < 2; side++)
                            {
                                double u = side == 0
                                    ? -_bMm * 0.5 + cover + ds + sd * 0.5
                                    : _bMm * 0.5 - cover - ds - sd * 0.5;
                                for (int i = 0; i < n; i++)
                                {
                                    double v = vBot + step * (i + 1);
                                    DrawBar(g, rect, scale, u, v, sd, SideColor);
                                }
                            }
                        }
                    }
                }

                // ---------- Đường kích thước ----------
                DrawDimH(g, textFont, rect, (float)_bMm);
                DrawDimV(g, textFont, rect, (float)_hMm);

                // ---------- Bước đai thực dùng ----------
                double tensionDia = _opt.BotCount > 0 ? _opt.BotDiaMm : maxDia;
                double h0 = _hMm - (cover + ds + tensionDia * 0.5);
                if (h0 < 50) h0 = Math.Max(50, _hMm * 0.5);
                double denseMax = Tcvn5574.ToMm(Tcvn5574.MaxStirrupSpacingDense(Tcvn5574.Mm(h0), _opt.HighStrengthConcrete));
                double midMax = Tcvn5574.ToMm(Tcvn5574.MaxStirrupSpacingMid(Tcvn5574.Mm(h0), _opt.HighStrengthConcrete));
                double dense = _opt.StirrupDenseMm > 0 ? Math.Min(_opt.StirrupDenseMm, denseMax) : Math.Floor(denseMax / 10.0) * 10.0;
                double mid = _opt.StirrupMidMm > 0 ? Math.Min(_opt.StirrupMidMm, midMax) : Math.Floor(midMax / 10.0) * 10.0;

                // ---------- Chú thích ----------
                float ly = area.Y + area.Height + 2;
                DrawLegend(g, textFont, smallFont, ly, cover, ds, dense, mid, denseMax, midMax, top, bot, sideDrawn);
            }
        }

        private List<BarLayer> BuildLayers(bool isTop, double inset, double ds)
        {
            var raw = new List<BarLayer>();
            if (isTop)
            {
                AddLayer(raw, true, 1, _opt.TopDiaMm, _opt.TopCount, BarScope.FullSpan);
                AddLayer(raw, true, 2, _opt.Top2DiaMm, _opt.Top2Count, _opt.Top2Scope);
                AddLayer(raw, true, 3, _opt.Top3DiaMm, _opt.Top3Count, _opt.Top3Scope);
            }
            else
            {
                AddLayer(raw, false, 1, _opt.BotDiaMm, _opt.BotCount, BarScope.FullSpan);
                AddLayer(raw, false, 2, _opt.Bot2DiaMm, _opt.Bot2Count, _opt.Bot2Scope);
                AddLayer(raw, false, 3, _opt.Bot3DiaMm, _opt.Bot3Count, _opt.Bot3Scope);
            }

            // Bố trí theo chiều cao giống engine.
            var res = new List<BarLayer>();
            BarLayer prev = null;
            double cursor = 0;
            foreach (BarLayer layer in raw)
            {
                if (prev == null)
                {
                    cursor = ds * 0.5 + layer.Dia * 0.5;
                }
                else
                {
                    double gap = Math.Max(prev.Dia, layer.Dia);
                    gap = Math.Max(gap, Tcvn5574.ToMm(Tcvn5574.MinClearSpacing(isTop, layer.Index)));
                    cursor += prev.Dia * 0.5 + gap + layer.Dia * 0.5;
                }
                layer.Vc = isTop ? _hMm * 0.5 - inset - cursor : -_hMm * 0.5 + inset + cursor;
                res.Add(layer);
                prev = layer;
            }

            // Giảm số thanh nếu bề rộng không đủ (giống engine).
            double u0 = -_bMm * 0.5 + inset + ds * 0.5;
            double u1 = _bMm * 0.5 - inset - ds * 0.5;
            foreach (BarLayer layer in res)
            {
                if (layer.Count <= 1) continue;
                double minClear = Math.Max(Tcvn5574.ToMm(Tcvn5574.MinClearSpacing(isTop, layer.Index)), layer.Dia);
                int maxCount = (int)Math.Floor((u1 - u0) / (layer.Dia + minClear)) + 1;
                if (maxCount < 2) layer.Count = 1;
                else if (layer.Count > maxCount) layer.Count = maxCount;
            }
            return res;
        }

        private static void AddLayer(List<BarLayer> list, bool isTop, int index, double dia, int count, BarScope scope)
        {
            if (count <= 0) return;
            list.Add(new BarLayer
            {
                Index = index,
                IsTop = isTop,
                Dia = Math.Max(dia, 1),
                Count = count,
                Scope = index == 1 ? BarScope.FullSpan : scope
            });
        }

        private void DrawLayer(Graphics g, RectangleF rect, float scale, BarLayer layer, double u0, double u1, bool isTop)
        {
            int count = layer.Count;
            if (count < 1) return;
            Color color = isTop ? TopColor : BotColor;
            if (count == 1)
            {
                DrawBar(g, rect, scale, (u0 + u1) * 0.5, layer.Vc, layer.Dia, color);
                return;
            }
            for (int i = 0; i < count; i++)
            {
                double u = u0 + (u1 - u0) * i / (count - 1);
                DrawBar(g, rect, scale, u, layer.Vc, layer.Dia, color);
            }
        }

        private static void DrawBar(Graphics g, RectangleF rect, float scale, double u, double v, double dia, Color color)
        {
            float x = rect.X + rect.Width * 0.5f + (float)u * scale;
            float y = rect.Y + rect.Height * 0.5f - (float)v * scale;
            float d = Math.Max(3.0f, (float)dia * scale);
            using (var brush = new SolidBrush(color))
            {
                g.FillEllipse(brush, x - d * 0.5f, y - d * 0.5f, d, d);
            }
        }

        private static void DrawDimH(Graphics g, Font font, RectangleF rect, float b)
        {
            float y = rect.Bottom + 16;
            using (var pen = new Pen(DimColor, 1f))
            {
                g.DrawLine(pen, rect.Left, y, rect.Right, y);
                g.DrawLine(pen, rect.Left, y - 4, rect.Left, y + 4);
                g.DrawLine(pen, rect.Right, y - 4, rect.Right, y + 4);
            }
            string s = "B = " + Num(b);
            SizeF sz = g.MeasureString(s, font);
            using (var brush = new SolidBrush(DimColor))
            {
                g.DrawString(s, font, brush, rect.Left + (rect.Width - sz.Width) * 0.5f, y + 1);
            }
        }

        private static void DrawDimV(Graphics g, Font font, RectangleF rect, float h)
        {
            float x = rect.Left - 16;
            using (var pen = new Pen(DimColor, 1f))
            {
                g.DrawLine(pen, x, rect.Top, x, rect.Bottom);
                g.DrawLine(pen, x - 4, rect.Top, x + 4, rect.Top);
                g.DrawLine(pen, x - 4, rect.Bottom, x + 4, rect.Bottom);
            }
            string s = "H = " + Num(h);
            SizeF sz = g.MeasureString(s, font);
            var state = g.Save();
            g.TranslateTransform(x - 3, rect.Top + rect.Height * 0.5f + sz.Width * 0.5f);
            g.RotateTransform(-90);
            using (var brush = new SolidBrush(DimColor))
            {
                g.DrawString(s, font, brush, 0, 0);
            }
            g.Restore(state);
        }

        private void DrawLegend(Graphics g, Font font, Font small, float y, double cover, double ds,
            double dense, double mid, double denseMax, double midMax,
            List<BarLayer> top, List<BarLayer> bot, bool sideDrawn)
        {
            float x = 12;
            float line = 14;

            using (var brush = new SolidBrush(Color.FromArgb(40, 40, 40)))
            {
                g.DrawString("B × H = " + Num(_bMm) + " × " + Num(_hMm) + " mm", font, brush, x, y);
                y += line;

                g.DrawString("Lớp bảo vệ: " + Num(cover) + " mm", font, brush, x, y);
                y += line;

                string denseText = "Đai Ø" + Num(ds) + " – gối a=" + Num(dense) + " (≤" + Num(denseMax) + ")";
                g.DrawString(denseText, font, brush, x, y);
                y += line;

                string midText = "Giữa nhịp a=" + Num(mid) + " (≤" + Num(midMax) + ")";
                g.DrawString(midText, font, brush, x, y);
                y += line;

                g.DrawString("Trên: " + LayerText(top), font, brush, x, y);
                y += line;

                g.DrawString("Dưới: " + LayerText(bot), font, brush, x, y);
                y += line;

                string note = sideDrawn ? "Có thép cấu tạo mặt bên (h > 700)." : "";
                if (_opt.BendAnchorage) note = (note.Length > 0 ? note + " " : "") + "Bẻ neo 90°.";
                if (_opt.ColumnRebar) note = (note.Length > 0 ? note + " " : "") + "Neo vào cột.";
                using (var smallBrush = new SolidBrush(Color.FromArgb(90, 90, 90)))
                {
                    g.DrawString(note.Length > 0 ? note : "Không bẻ neo.", small, smallBrush, x, y);
                }
            }
        }

        private static string LayerText(List<BarLayer> layers)
        {
            if (layers.Count == 0) return "—";
            var parts = new List<string>(layers.Count);
            foreach (BarLayer l in layers)
            {
                string p = l.Count.ToString(CultureInfo.InvariantCulture) + "Ø" + Num(l.Dia);
                if (l.Index > 1)
                {
                    if (l.Scope == BarScope.EndZones) p += " (gối)";
                    else if (l.Scope == BarScope.MidSpan) p += " (nhịp)";
                }
                parts.Add(p);
            }
            return string.Join(" + ", parts.ToArray());
        }

        private static string Num(double v)
        {
            return v.ToString("0.#", CultureInfo.InvariantCulture);
        }
    }
}
