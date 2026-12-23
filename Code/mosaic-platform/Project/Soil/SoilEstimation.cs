using System;

namespace Mosaic.Project
{
    /// <summary>
    /// The soil's hydraulic properties estimated as the former application's soil form estimated them: the texture
    /// tables, the pedotransfer and retention-curve equations, the four strategies' passes over the
    /// layers, the layers' mineralisation constant.
    ///
    /// <para><b>Moved, not rewritten.</b> The tables and the equations are the form's text, the
    /// expressions as they were, so that the doubles come out the same — and what it got wrong with
    /// them stays: the second pass of the class PTFs keeps the texture of the LAST layer of the first
    /// pass; the SWRC strategy keeps b positive where the continuous PTFs negate it; Campbell's moisture
    /// returns −999 for an unknown point. What the form read from its controls — the per-layer box, the
    /// classification combo — is a parameter here.</para>
    ///
    /// <para><b>Where a value lands is the model's business</b>, as before: a layer's SSAT, its Clay, its
    /// AirEntry write their « Est » or « User » field according to the soil's strategy at the moment of
    /// writing, so a strategy's pass sets the strategy first (<see cref="Estimate"/>).</para>
    /// </summary>
    public static class SoilEstimation
    {
        /// <summary>
        /// The soil's strategy, run as the form runs it once settled: what it sets on the soil, its pass
        /// over the layers, the percolation flags, then the layers' mineralisation constant and the
        /// organic nitrogen when the soil asks for them. The layers are sorted by depth first, as every
        /// edit of the form's grid sorted them.
        /// </summary>
        public static void Estimate(SoilItem soil)
        {
            if (soil == null) return;
            soil.Sort();

            switch (soil.HydraulicStrategy)
            {
                case "Class PTFs":
                    soil.EstimateHydraulicProperties = true;
                    soil.Swrc = "Campbell";
                    ClassPtfLayers(soil, soil.PropEachLayers, soil.TextureClassificationSystem);
                    soil.IsKqlCalc = true;
                    soil.IsKqlUsed = true;
                    soil.IsKqCalcStatic = true;
                    break;

                case "Continuous PTFs":
                    soil.EstimateHydraulicProperties = true;
                    soil.Swrc = "Campbell";
                    soil.PropEachLayers = true;
                    ContinuousPtfMoisture(soil);
                    ContinuousPtfCampbell(soil);
                    soil.IsKqCalcStatic = soil.IsKqlCalc;
                    break;

                case "Swrc":
                    soil.EstimateHydraulicProperties = true;
                    soil.Swrc = "Campbell";
                    soil.PropEachLayers = true;
                    SwrcLayers(soil);
                    soil.IsKqCalcStatic = soil.IsKqlCalc;
                    break;

                case "Moisture":
                    soil.EstimateHydraulicProperties = true;
                    MoistureLayers(soil, soil.PropEachLayers);
                    soil.IsKqCalcStatic = soil.IsKqlCalc;
                    break;

                default:
                    soil.EstimateHydraulicProperties = false;
                    soil.IsKqCalcStatic = soil.IsKqlCalc;
                    break;
            }

            if (soil.CalcKoRate) KoLayers(soil);
            if (soil.IsOrgNCalc) _ = soil.NoEst;   // reading it refreshes what No returns
        }

        // ------------------------------------------------------------------ the strategies' passes

        /// <summary>The class PTFs: clay, silt and sand from the texture, then bulk density, Campbell and moisture.</summary>
        public static void ClassPtfLayers(SoilItem soil, bool eachLayer, string system)
        {
            string texture = "";
            if (soil != null)
            {
                var currentLayers = soil.Layers;

                foreach (SoilLayer sl in currentLayers)
                {
                    if (eachLayer) texture = sl.Texture;
                    else texture = soil.TextureClass;
                    double[] parms = ClayFromTexture(texture);
                    sl.Clay = parms[0];
                    sl.Silt = parms[1];
                    sl.Sand = parms[2];
                }

                foreach (SoilLayer sl in currentLayers)
                {
                    sl.Bd = ModifyBd(sl.Bd, sl.COrg, true, texture);
                    if (eachLayer)
                    {
                        double[] parmsTexture = CampbellFromTexture(system, sl.Texture, sl.Bd);
                        sl.AirEntry = parmsTexture[0];
                        sl.B = parmsTexture[1];
                    }
                    else
                    {
                        double[] parmsTexture = CampbellFromTexture(system, soil.TextureClass, sl.Bd);
                        soil.AirEntryWatPot = parmsTexture[0];
                        soil.B = parmsTexture[1];
                    }

                    double[] parms = MoistureFromTexture(system, texture, sl.Bd);
                    sl.SSAT = parms[0];
                    sl.SDUL = parms[1];
                    sl.SLL = parms[2];

                }
            }
        }

        /// <summary>The continuous PTFs' first pass: bulk density, saturation, field capacity, wilting point.</summary>
        public static void ContinuousPtfMoisture(SoilItem soil)
        {
            var currentLayers = soil.Layers;

            foreach (SoilLayer sl in currentLayers)
            {
                sl.Bd = ModifyBd(sl.Bd, sl.COrg, false, null);
                sl.SSAT = SatFromBd(sl.Bd, sl.COrg);
                sl.SDUL = FcFromSoil(sl.Clay, sl.Sand, sl.COrg);
                sl.SLL = LlFromSoil(sl.Clay, sl.Sand);
            }
        }

        /// <summary>The continuous PTFs' second pass: Campbell's b — negated — and air-entry potential, from the moisture.</summary>
        public static void ContinuousPtfCampbell(SoilItem soil)
        {
            var currentLayers = soil.Layers;

            foreach (SoilLayer sl in currentLayers)
            {
                sl.B = -CampbellEquationB4(sl.SSAT, sl.SDUL, sl.SLL, sl.Clay, sl.Sand, sl.COrg);
                sl.AirEntry = CampbellEquationPot4(sl.B, sl.SSAT, sl.SDUL, sl.SLL, sl.Clay, sl.Sand, sl.COrg);
            }
        }

        /// <summary>The SWRC strategy: Campbell's b and air-entry potential fitted to the moisture points.</summary>
        public static void SwrcLayers(SoilItem soil)
        {
            var currentLayers = soil.Layers;

            foreach (SoilLayer sl in currentLayers)
            {
                double b = CampbellEquationB(sl.SSAT, sl.SDUL, sl.SLL);
                double potE = CampbellEquationPot(b, sl.SSAT, sl.SDUL, sl.SLL);
                sl.B = b;
                sl.AirEntry = potE;
            }
        }

        /// <summary>The moisture strategy: the moisture points from the retention curve, per layer or for the profile.</summary>
        public static void MoistureLayers(SoilItem soil, bool eachLayer)
        {
            var currentLayers = soil.Layers;

            foreach (SoilLayer sl in currentLayers)
            {
                if (eachLayer)
                {
                    if (soil.Swrc == "Campbell")
                    {
                        sl.SSAT = MoistureFromCampbell(sl.Bd, /*-0.001,*/ sl.AirEntry, sl.B, "SAT") * 100.0;
                        sl.SDUL = MoistureFromCampbell(sl.Bd, /*-0.010,*/ sl.AirEntry, sl.B, "FC") * 100.0;
                        sl.SLL = MoistureFromCampbell(sl.Bd, /*-1.585,*/ sl.AirEntry, sl.B, "WP") * 100.0;
                    }
                    else if (soil.Swrc == "van Genuchten")
                    {
                        sl.SSAT = MoistureFromVanGenuchten(sl.Residual / 100.0, sl.Saturated / 100.0, sl.Alpha, sl.N, -0.001) * 100.0;
                        sl.SDUL = MoistureFromVanGenuchten(sl.Residual / 100.0, sl.Saturated / 100.0, sl.Alpha, sl.N, -0.010) * 100.0;
                        sl.SLL = MoistureFromVanGenuchten(sl.Residual / 100.0, sl.Saturated / 100.0, sl.Alpha, sl.N, -1.585) * 100.0;
                    }
                }
                else
                {
                    if (soil.Swrc == "Campbell")
                    {
                        sl.SSAT = MoistureFromCampbell(sl.Bd, /*-0.001,*/ soil.AirEntryWatPot, soil.B, "SAT") * 100.0;
                        sl.SDUL = MoistureFromCampbell(sl.Bd, /*-0.010,*/ soil.AirEntryWatPot, soil.B, "FC") * 100.0;
                        sl.SLL = MoistureFromCampbell(sl.Bd, /*-1.585,*/ soil.AirEntryWatPot, soil.B, "WP") * 100.0;
                    }
                    else if (soil.Swrc == "van Genuchten")
                    {
                        sl.SSAT = MoistureFromVanGenuchten(soil.ResidualWat / 100.0, soil.SaturatedWat / 100.0, soil.Alpha, soil.N, -0.001) * 100.0;
                        sl.SDUL = MoistureFromVanGenuchten(soil.ResidualWat / 100.0, soil.SaturatedWat / 100.0, soil.Alpha, soil.N, -0.010) * 100.0;
                        sl.SLL = MoistureFromVanGenuchten(soil.ResidualWat / 100.0, soil.SaturatedWat / 100.0, soil.Alpha, soil.N, -1.585) * 100.0;
                    }
                }
            }
        }

        /// <summary>Each layer's mineralisation constant (KoEst), from the soil's response parameters.</summary>
        public static void KoLayers(SoilItem soil)
        {
            if (soil == null) return;
            var currentLayers = soil.Layers;

            foreach (SoilLayer sl in currentLayers)
            {
                sl.KoEst = Math.Round(soil.Kopot * soil.ActOrgN * Math.Exp(-soil.ClayContResp * sl.Clay * 10 / 1000) *
               Math.Exp(-soil.PHResp * (soil.PH - soil.OptpH) * (soil.PH - soil.OptpH)) *
               (soil.CNSlope * Math.Exp(-soil.CNratioRespCoeff * (soil.CtoN - soil.OptCNratio) *
               (soil.CtoN - soil.OptCNratio)) + soil.CNintercept) * 1 / (1 + (soil.CaCO3resp * soil.Caco3 / 1000)), 5);
            }
        }

        // ------------------------------------------------------------------ tables and equations

        public static double[] MoistureFromTexture(string system, string texture, double bd)
        {
            if (system == "HYPRES with bulk density")
            {
                if (texture == "Very fine")
                {
                    if (bd >= 1.1 && bd < 1.3) return new double[] { 44.20, 40.92, 29.55 };
                    else if (bd >= 1.3 && bd < 1.5) return new double[] { 42.90, 37.74, 29.99 };
                    else if (bd >= 1.5 && bd <= 1.7) return new double[] { 36.85, 35.48, 25.89 };

                }
                else if (texture == "Fine")
                {
                    if (bd >= 1.0 && bd < 1.4) return new double[] { 41.05, 36.32, 26.84 };
                    else if (bd >= 1.4 && bd < 1.6) return new double[] { 35.80, 32.74, 24.03 };
                    else if (bd >= 1.6 && bd < 1.8) return new double[] { 32.80, 32.51, 23.22 };
                    //else if (bd >= 1.6 && bd <= 1.8) return new double[] { 40.85, 32.8, 24.99 };

                }
                else if (texture == "Medium fine")
                {
                    if (bd >= 1.2 && bd < 1.4) return new double[] { 32.45, 27.33, 14.34 };
                    else if (bd >= 1.4 && bd < 1.6) return new double[] { 32.85, 29.70, 15.90 };
                    else if (bd >= 1.6 && bd <= 1.8) return new double[] { 32.95, 32.81, 18.51 };

                }
                else if (texture == "Medium")
                {
                    if (bd >= 1.2 && bd < 1.4) return new double[] { 31.80, 31.44, 13.97 };
                    else if (bd >= 1.4 && bd < 1.6) return new double[] { 30.60, 28.85, 14.29 };
                    else if (bd >= 1.6 && bd < 1.8) return new double[] { 28.80, 29.54, 15.32 };
                    else if (bd >= 1.8 && bd <= 2.0) return new double[] { 27.35, 26.18, 16.82 };

                }
                else if (texture == "Coarse")
                {
                    if (bd >= 1.2 && bd < 1.4) return new double[] { 17.50, 10.77, 5.19 };
                    else if (bd >= 1.4 && bd < 1.6) return new double[] { 16.15, 9.18, 4.84 };
                    else if (bd >= 1.6 && bd < 1.8) return new double[] { 19.70, 15.44, 6.55 };
                    else if (bd >= 1.8 && bd <= 2.0) return new double[] { 15.35, 10.25, 4.48 };

                }
                return new double[] { double.NaN, double.NaN, double.NaN };
            }

            else if (texture == "Very fine") return new double[] { 42.35, 40.17, 29.92 };
            else if (texture == "Fine") return new double[] { 37.30, 35.58, 24.73 };
            else if (texture == "Medium fine") return new double[] { 32.80, 29.53, 16.02 };
            else if (texture == "Medium") return new double[] { 29.90, 29.42, 14.75 };
            else if (texture == "Coarse") return new double[] { 17.90, 12.17, 5.63 };
            else if (texture == "Sand") return new double[] { 29.55, 6.68, 2.18 };
            else if (texture == "Loamy Sand") return new double[] { 31.78, 11.31, 4.25 };
            else if (texture == "Sandy Loam") return new double[] { 37.18, 21.55, 7.80 };
            else if (texture == "Loam") return new double[] { 39.02, 26.90, 10.92 };
            else if (texture == "Silt") return new double[] { 39.02, 26.90, 10.92 };
            else if (texture == "Silt Loam") return new double[] { 45.86, 34.72, 13.19 };
            else if (texture == "Sandy Clay Loam") return new double[] { 31.74, 23.87, 11.97 };
            else if (texture == "Clay Loam") return new double[] { 37.59, 30.29, 16.45 };
            else if (texture == "Silty Clay Loam") return new double[] { 42.03, 36.36, 19.43 };
            else if (texture == "Sandy Clay") return new double[] { 31.35, 27.09, 18.16 };
            else if (texture == "Silty Clay") return new double[] { 41.40, 37.04, 22.50 };
            else if (texture == "Clay") return new double[] { 37.81, 34.11, 22.32 };
            else return new double[] { double.NaN, double.NaN, double.NaN };
        }

        public static double[] CampbellFromTexture(string system, string texture, double bd)
        {
            if (system == "HYPRES with bulk density")
            {
                if (texture == "Very fine")
                {
                    if (bd >= 1.1 && bd < 1.3) return new double[] { -0.003054, 15.3895 };
                    else if (bd >= 1.3 && bd < 1.5) return new double[] { -0.000610, 21.8026 };
                    else if (bd >= 1.5 && bd <= 1.7) return new double[] { -0.005481, 15.898 };

                }
                else if (texture == "Fine")
                {
                    if (bd >= 1.0 && bd < 1.4) return new double[] { -0.005689, 13.1196 };
                    else if (bd >= 1.4 && bd < 1.6) return new double[] { -0.002356, 16.1913 };
                    else if (bd >= 1.6 && bd < 1.8) return new double[] { -0.008778, 14.880 };
                    
                }
                else if (texture == "Medium fine")
                {
                    if (bd >= 1.2 && bd < 1.4) return new double[] { -0.002631, 7.7701 };
                    else if (bd >= 1.4 && bd < 1.6) return new double[] { -0.004457, 8.0185 };
                    else if (bd >= 1.6 && bd <= 1.8) return new double[] { -0.009623, 8.7521 };

                }
                else if (texture == "Medium")
                {
                    if (bd >= 1.2 && bd < 1.4) return new double[] { -0.009325, 6.1757 };
                    else if (bd >= 1.4 && bd < 1.6) return new double[] { -0.006576, 7.1286 };
                    else if (bd >= 1.6 && bd < 1.8) return new double[] { -0.012122, 7.6364 };
                    else if (bd >= 1.8 && bd <= 2.0) return new double[] { -0.006106, 11.3176 };

                }
                else if (texture == "Coarse")
                {
                    if (bd >= 1.2 && bd < 1.4) return new double[] { -0.000359, 6.8546 };
                    else if (bd >= 1.4 && bd < 1.6) return new double[] { -0.000120, 7.8346 };
                    else if (bd >= 1.6 && bd < 1.8) return new double[] { -0.002404, 5.8468 };
                    else if (bd >= 1.8 && bd <= 2.0) return new double[] { -0.000870, 6.0471 };

                }
                else return new double[] { double.NaN, double.NaN, double.NaN };
                return new double[] { double.NaN, double.NaN, double.NaN };
            }
            else if (texture == "Very fine") return new double[] { -0.004064, 17.0067 };
            else if (texture == "Fine") return new double[] { -0.005213, 13.7769 };
            else if (texture == "Medium fine") return new double[] { -0.004232, 8.1951 };
            else if (texture == "Medium") return new double[] { -0.008893, 7.2581 };
            else if (texture == "Coarse") return new double[] { -0.000811, 6.5074 };
            else if (texture == "Sand") return new double[] { -0.000013, 4.4678 };
            else if (texture == "Loamy Sand") return new double[] { -0.000050, 5.1258 };
            else if (texture == "Sandy Loam") return new double[] { -0.000678, 4.9335 };
            else if (texture == "Loam") return new double[] { -0.001264, 5.5573 };
            else if (texture == "Silt") return new double[] { -0.001264, 5.5573 };
            else if (texture == "Silt Loam") return new double[] { -0.002370, 5.1770 };
            else if (texture == "Sandy Clay Loam") return new double[] { -0.001260, 7.2636 };
            else if (texture == "Clay Loam") return new double[] { -0.001702, 8.2044 };
            else if (texture == "Silty Clay Loam") return new double[] { -0.003135, 7.9976 };
            else if (texture == "Sandy Clay") return new double[] { -0.001605, 12.5322 };
            else if (texture == "Silty Clay") return new double[] { -0.003269, 10.0491 };
            else if (texture == "Clay") return new double[] { -0.002968, 11.8169 };
            else return new double[] { double.NaN, double.NaN };
        }

        public static string[] Textures(string classTexture)
        {
            if (classTexture.Contains("HYPRES"))
            {
                return new string[] { "Very fine", "Fine", "Medium fine", "Medium", "Coarse" };
            }
            else if (classTexture.Contains("USDA"))
            {
                return new string[] { "Sand", "Loamy Sand", "Sandy Loam", "Loam", "Silt", "Silt Loam", "Sandy Clay Loam", "Clay Loam",
                    "Silty Clay Loam", "Sandy Clay", "Silty Clay", "Clay" };
            }
            else return new string[] { "" };
        }

        public static double[] ClayFromTexture(string texture)
        {
            if (texture == "Very fine") return new double[] { 73, 14, 13 };
            else if (texture == "Fine") return new double[] { 46, 27, 27 };
            else if (texture == "Medium fine") return new double[] { 17, 75, 8 };
            else if (texture == "Medium") return new double[] { 18, 40, 42 };
            else if (texture == "Coarse") return new double[] { 8, 13, 79 };
            else if (texture == "Sand") return new double[] { 4, 4, 92 };
            else if (texture == "Loamy Sand") return new double[] { 5, 12, 83 };
            else if (texture == "Sandy Loam") return new double[] { 10, 25, 65 };
            else if (texture == "Loam") return new double[] { 18, 40, 42 };
            else if (texture == "Silt") return new double[] { 6, 87, 7 };
            else if (texture == "Silt Loam") return new double[] { 13, 64, 23 };
            else if (texture == "Sandy Clay Loam") return new double[] { 27, 13, 60 };
            else if (texture == "Clay Loam") return new double[] { 33, 35, 32 };
            else if (texture == "Silty Clay Loam") return new double[] { 34, 55, 11 };
            else if (texture == "Sandy Clay") return new double[] { 41, 7, 52 };
            else if (texture == "Silty Clay") return new double[] { 46, 47, 7 };
            else if (texture == "Clay") return new double[] { 62, 19, 19 };
            else return new double[] { double.NaN, double.NaN, double.NaN };
        }

        public static double MoistureFromCampbell(double bd, /*double soil,*/ double airEntry, double b, string th)
        {
            switch (th)
            {
                case "SAT": return (1 - (bd / 2.65)) * 0.95;
                case "FC": return ((1 - (bd / 2.65)) * 0.95) * (Math.Pow(-0.01 / airEntry, 1 / -b));
                case "WP": return ((1 - (bd / 2.65)) * 0.95) * (Math.Pow(-1.5 / airEntry, 1 / -b));
                default: return -999.0;
            }
        }

        public static double MoistureFromVanGenuchten(double residual, double saturated, double alpha, double n, double soil)
        {
            return residual + ((saturated - residual) / Math.Pow(1 + Math.Pow(Math.Abs(10000 * alpha * soil), n), 1 - 1 / n));
        }

        public static double CampbellEquationB4(double sat, double fc, double ll, double clay, double sand, double carbon)
        {
            double pot33 = 0;
            if (carbon != 0) pot33 = 100 * (0.219 + 3.30 * 0.001 * clay - 1.16 * 0.001 * sand + 1.38 * 0.01 * carbon);
            else pot33 = 100 * (0.236 + 3.15 * 0.001 * clay - 1.27 * 0.001 * sand);

            double numB, denomB, meanMoisture, meanWatPot;

            meanMoisture = (Math.Log10(sat / fc) + Math.Log10(fc / fc) + Math.Log10(ll / fc) + Math.Log10(pot33 / fc)) / 4;
            meanWatPot = (Math.Log10(0.001) + Math.Log10(0.010) + Math.Log10(1.585) + Math.Log10(0.033)) / 4;

            numB = (Math.Log10(sat / fc) - meanMoisture) * (Math.Log10(0.001) - meanWatPot);
            numB += (Math.Log10(fc / fc) - meanMoisture) * (Math.Log10(0.010) - meanWatPot);
            numB += (Math.Log10(ll / fc) - meanMoisture) * (Math.Log10(1.585) - meanWatPot);
            numB += (Math.Log10(pot33 / fc) - meanMoisture) * (Math.Log10(0.033) - meanWatPot);

            denomB = Math.Pow(Math.Log10(sat / fc) - meanMoisture, 2);
            denomB += Math.Pow(Math.Log10(fc / fc) - meanMoisture, 2);
            denomB += Math.Pow(Math.Log10(ll / fc) - meanMoisture, 2);
            denomB += Math.Pow(Math.Log10(pot33 / fc) - meanMoisture, 2);

            return numB / denomB;
        }

        public static double CampbellEquationPot4(double b, double sat, double fc, double ll, double clay, double sand, double carbon)
        {
            double pot33 = 0;
            if (carbon != 0) pot33 = 100 * (0.219 + 3.30 * 0.001 * clay - 1.16 * 0.001 * sand + 1.38 * 0.01 * carbon);
            else pot33 = 100 * (0.236 + 3.15 * 0.001 * clay - 1.27 * 0.001 * sand);

            double potLogMean, waterPot, meanMoisture;

            meanMoisture = (Math.Log10(sat / fc) + Math.Log10(fc / fc) + Math.Log10(ll / fc) + Math.Log10(pot33 / fc)) / 4;
            potLogMean = (Math.Log10(0.001) + Math.Log10(0.010) + Math.Log10(1.585) + Math.Log10(0.033)) / 4;

            waterPot = Math.Pow(10, potLogMean - b * meanMoisture);
            waterPot = -waterPot;

            return waterPot;
        }

        public static double CampbellEquationB(double sat, double fc, double ll)
        {
            double numB, denomB, meanMoisture, meanWatPot;

            meanMoisture = (Math.Log10(sat / fc) + Math.Log10(fc / fc) + Math.Log10(ll / fc)) / 3;
            meanWatPot = (Math.Log10(0.001) + Math.Log10(0.010) + Math.Log10(1.585)) / 3;

            numB = (Math.Log10(sat / fc) - meanMoisture) * (Math.Log10(0.001) - meanWatPot);
            numB += (Math.Log10(fc / fc) - meanMoisture) * (Math.Log10(0.010) - meanWatPot);
            numB += (Math.Log10(ll / fc) - meanMoisture) * (Math.Log10(1.585) - meanWatPot);

            denomB = Math.Pow(Math.Log10(sat / fc) - meanMoisture, 2);
            denomB += Math.Pow(Math.Log10(fc / fc) - meanMoisture, 2);
            denomB += Math.Pow(Math.Log10(ll / fc) - meanMoisture, 2);

            return numB / denomB;
        }

        public static double CampbellEquationPot(double b, double sat, double fc, double ll)
        {
            double potLogMean, waterPot, meanMoisture;

            meanMoisture = (Math.Log10(sat / fc) + Math.Log10(fc / fc) + Math.Log10(ll / fc)) / 3;
            potLogMean = (Math.Log10(0.001) + Math.Log10(0.010) + Math.Log10(1.585)) / 3;

            waterPot = Math.Pow(10, potLogMean - b * meanMoisture);
            waterPot = -waterPot;

            return waterPot;
        }

        public static double SatFromBd(double bulk, double carbon)
        {
            return 100 * 0.95 * (1 - bulk / 2.65);
        }

        public static double FcFromSoil(double clay, double sand, double carbon)
        {
            if (carbon == 0) return 100 * (0.278 + 2.45 * 0.001 * clay - 1.35 * 0.001 * sand);
            else return 100 * (0.266 + 2.46 * 0.001 * clay - 1.30 * 0.001 * sand + 1.63 * 0.01 * carbon);
        }

        public static double LlFromSoil(double clay, double sand)
        {
            return 100 * (0.080 + 4.01 * 0.001 * clay - 2.96 * 0.0001 * sand);
        }

        public static double ModifyBd(double bulk, double carbon, bool isTexture, string texture)
        {
            if (isTexture)
            {
                if (texture == "Very fine" && (bulk < 1.1 || bulk > 1.7)) return 1.4;
                else if (texture == "Fine" && (bulk < 1.0 || bulk > 1.8)) return 1.4;
                else if (texture == "Medium fine" && (bulk < 1.2 || bulk > 1.8)) return 1.5;
                else if (texture == "Medium" && (bulk < 1.2 || bulk > 2.0)) return 1.6;
                else if (texture == "Coarse" && (bulk < 1.2 || bulk > 2.0)) return 1.6;
                else if (texture == null) return 1.5;
                else return bulk;
            }
            else
            {
                if (bulk == 0)
                {
                    if (carbon == 0) return 1.4;
                    else return 1 / (0.635 + 0.059 * carbon);
                }
                else return bulk;
            }
        }
    }
}
