using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Project;

namespace Mosaic.Runs
{
    /// <summary>
    /// <b>Parameter overrides: the values a caller substitutes into a project before it runs.</b>
    ///
    /// <para>Eight families — varietal and non-varietal crop parameters, soil values, soil layers, site
    /// values, management values, management by date, management by growth stage — each arriving as a
    /// dictionary keyed by the item's name, then by the parameter's.</para>
    ///
    /// <para><b>It was 624 lines in the middle of <c>RunItemModeMulti.StepRun</c></b>, which is a method
    /// whose job is to step one run of a matrix. Applying overrides is neither stepping nor output: it
    /// is what you do to the project items between resolving them and starting. Moving it out is what
    /// leaves StepRun readable, and it costs nothing — the code below is the original, unchanged.</para>
    ///
    /// <para><b>The parameter list is long and that is the honest translation.</b> Five items, five
    /// names and eight dictionaries is what the block reads; grouping them would be a second change on
    /// top of a move, and a move that changes nothing is the one you can verify by running it.</para>
    /// </summary>
    public static class ParameterOverrides
    {
        /// <summary>
        /// Substitutes every override that names one of these items. An item nobody names is left
        /// exactly as the project file had it.
        /// </summary>
        public static void ApplyTo(
            ManagementItem mi, string miName,
            CropParameterItem pi, string piName,
            SiteItem sii, string siiName,
            SoilItem soi, string soiName,
            CropParameterItem vi, string viName,
            Dictionary<string, Dictionary<string, double>> VarietalPars,
            Dictionary<string, Dictionary<string, double>> NonVarietalPars,
            Dictionary<string, Dictionary<string, dynamic>> SoilParVals,
            Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers,
            Dictionary<string, Dictionary<string, dynamic>> SiteParVals,
            Dictionary<string, Dictionary<string, dynamic>> ManParVals,
            Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate,
            Dictionary<string, Dictionary<string, dynamic[]>> ManByGS)
        {
            #region override some parameters


            //if (!SkipOverrideForRuns.Contains(exName))
            //{

            #region Varietal and Non-Varietal Parameters

            if (VarietalPars != null && VarietalPars.Count() > 0)
            {

                foreach (string varOverride in VarietalPars.Keys)
                {
                    foreach (string parName in VarietalPars[varOverride].Keys)
                    {
                        if (varOverride == viName)
                        {
                            vi.ParamValue[parName] = VarietalPars[varOverride][parName];
                        }
                    }
                }

            }

            if (NonVarietalPars != null && NonVarietalPars.Count() > 0)
            {

                foreach (string NonVarOveride in NonVarietalPars.Keys)
                {
                    foreach (string nonParName in NonVarietalPars[NonVarOveride].Keys)
                    {
                        if (NonVarOveride == piName)
                        {
                            pi.ParamValue[nonParName] = NonVarietalPars[NonVarOveride][nonParName];
                        }
                    }
                }

            }

           



            #endregion

            #region Soil

            #region values

            if (SoilParVals != null && SoilParVals.Count() > 0)
            {
                foreach (string SoilOveride in SoilParVals.Keys)
                {
                    foreach (string soilvalName in SoilParVals[SoilOveride].Keys)
                    {
                        if (SoilOveride == soiName)
                        {
                            switch (soilvalName)
                            {

                                #region Override

                                case "CtoN": soi.CtoN = SoilParVals[SoilOveride][soilvalName]; break;
                                case "Kq": soi.Kq = SoilParVals[SoilOveride][soilvalName]; break;
                                case "No": soi.No = SoilParVals[SoilOveride][soilvalName]; break;
                                case "MicrobialUseEfficiency": soi.MicrobialUseEfficiency = SoilParVals[SoilOveride][soilvalName]; break;
                                case "MaxMineralizationDepth": soi.MaxMineralizationDepth = SoilParVals[SoilOveride][soilvalName]; break;
                                case "PH": soi.PH = SoilParVals[SoilOveride][soilvalName]; break;
                                case "ParticleDensity": soi.ParticleDensity = SoilParVals[SoilOveride][soilvalName]; break;
                                case "Fnx": soi.Fnx = SoilParVals[SoilOveride][soilvalName]; break;
                                case "AmmoniumMin": soi.AmmoniumMin = SoilParVals[SoilOveride][soilvalName]; break;
                                case "PHminNit": soi.PHminNit = SoilParVals[SoilOveride][soilvalName]; break;
                                case "PHmaxNit": soi.PHmaxNit = SoilParVals[SoilOveride][soilvalName]; break;
                                case "TNitOpt": soi.TNitOpt = SoilParVals[SoilOveride][soilvalName]; break;
                                case "ScaleTnitOpt": soi.ScaleTnitOpt = SoilParVals[SoilOveride][soilvalName]; break;
                                case "Hminn": soi.Hminn = SoilParVals[SoilOveride][soilvalName]; break;
                                case "Hoptn": soi.Hoptn = SoilParVals[SoilOveride][soilvalName]; break;
                                case "MinCDenit": soi.MinCDenit = SoilParVals[SoilOveride][soilvalName]; break;
                                case "MaxCDenit": soi.MaxCDenit = SoilParVals[SoilOveride][soilvalName]; break;
                                case "MinDenitPot": soi.MinDenitPot = SoilParVals[SoilOveride][soilvalName]; break;
                                case "MaxDenitPot": soi.MaxDenitPot = SoilParVals[SoilOveride][soilvalName]; break;
                                case "HalfSatFNO3denit": soi.HalfSatFNO3denit = SoilParVals[SoilOveride][soilvalName]; break;
                                case "TDenitOpt": soi.TDenitOpt = SoilParVals[SoilOveride][soilvalName]; break;
                                case "ScaleTdenitOpt": soi.ScaleTdenitOpt = SoilParVals[SoilOveride][soilvalName]; break;
                                case "Wfpsc": soi.Wfpsc = SoilParVals[SoilOveride][soilvalName]; break;
                                case "PHminDenit": soi.PHminDenit = SoilParVals[SoilOveride][soilvalName]; break;
                                case "PHmaxDenit": soi.PHmaxDenit = SoilParVals[SoilOveride][soilvalName]; break;
                                case "MaxDepthDenit": soi.MaxDepthDenit = SoilParVals[SoilOveride][soilvalName]; break;


                                case "IsKqlUsed": soi.IsKqlUsed = SoilParVals[SoilOveride][soilvalName]; break;
                                case "IsKqlCalc": soi.IsKqlCalc = SoilParVals[SoilOveride][soilvalName]; break;
                                case "IsOrgNCalc": soi.IsOrgNCalc = SoilParVals[SoilOveride][soilvalName]; break;

                                default: throw new Exception("Regular Soil parameter to override unknown");

                                    #endregion

                            }
                        }
                    }
                }
            }

            #endregion


            #region Layers


            if (SoilLayers != null && SoilLayers.Count() > 0)
            {

                foreach (string soilname in SoilLayers.Keys)
                {
                    if (soilname == soiName)
                    {
                        foreach (int ilayer in SoilLayers[soilname].Keys)
                        {
                            if (ilayer < soi.Layers.Count)
                            {

                                #region Override Existing Layer parrameters

                                foreach (string parname in SoilLayers[soilname][ilayer].Keys)
                                {

                                    switch (parname)
                                    {
                                        case "Clay": soi.Layers[ilayer].Clay = SoilLayers[soilname][ilayer][parname]; break;
                                        case "Kql": soi.Layers[ilayer].Kql = SoilLayers[soilname][ilayer][parname]; break;
                                        case "SSAT": soi.Layers[ilayer].SSAT = SoilLayers[soilname][ilayer][parname]; break;
                                        case "SDUL": soi.Layers[ilayer].SDUL = SoilLayers[soilname][ilayer][parname]; break;
                                        case "SLL": soi.Layers[ilayer].SLL = SoilLayers[soilname][ilayer][parname]; break;
                                        case "Depth": soi.Layers[ilayer].Depth = SoilLayers[soilname][ilayer][parname]; break;

                                        default: throw new Exception("Layer soil parameter to override unknown");

                                    }


                                }

                                #endregion

                            }
                            else
                            {
                                #region Create a New soil layer at the bottom and valorize parmeters

                                //If a parameter is not provided its default value is considered
                                foreach (string parname in SoilLayers[soilname][ilayer].Keys)
                                {
                                    soi.Layers.Add(new SoilLayer());
                                    int nlayers = soi.Layers.Count - 1;

                                    switch (parname)
                                    {
                                        case "Clay": soi.Layers[nlayers].Clay = SoilLayers[soilname][ilayer][parname]; break;
                                        case "Kql": soi.Layers[nlayers].Kql = SoilLayers[soilname][ilayer][parname]; break;
                                        case "SSAT": soi.Layers[nlayers].SSAT = SoilLayers[soilname][ilayer][parname]; break;
                                        case "SDUL": soi.Layers[nlayers].SDUL = SoilLayers[soilname][ilayer][parname]; break;
                                        case "SLL": soi.Layers[nlayers].SLL = SoilLayers[soilname][ilayer][parname]; break;
                                        case "Depth": soi.Layers[nlayers].Depth = SoilLayers[soilname][ilayer][parname]; break;

                                        default: throw new Exception("Layer soil parameter to override unknown");

                                    }


                                    #endregion
                                }

                            }

                        }
                    }
                }
            }
            #endregion


            #endregion

            #region Site

            #region Values

            if (SiteParVals != null && SiteParVals.Count() > 0)
            {
                foreach (string SiteOveride in SiteParVals.Keys)
                {
                    foreach (string sitevalName in SiteParVals[SiteOveride].Keys)
                    {
                        if (SiteOveride == siiName)
                        {
                            switch (sitevalName)
                            {
                                #region Override

                                case "Latitude": sii.Latitude = SiteParVals[SiteOveride][sitevalName]; break;
                                case "Longitude": sii.Longitude = SiteParVals[SiteOveride][sitevalName]; break;
                                case "Elevation": sii.Elevation = SiteParVals[SiteOveride][sitevalName]; break;
                                case "MeasurementHeight": sii.MeasurementHeight = SiteParVals[SiteOveride][sitevalName]; break;
                                case "SowingWindowType": sii.SowingWindowType = (int)SiteParVals[SiteOveride][sitevalName]; break;
                                case "MinSowWinLength": sii.MinSowWinLength = (int)SiteParVals[SiteOveride][sitevalName]; break;
                                case "InitSowWindow": sii.InitSowWindow = (int)SiteParVals[SiteOveride][sitevalName]; break;
                                case "CheckDaysTemp": sii.CheckDaysTemp = (int)SiteParVals[SiteOveride][sitevalName]; break;
                                case "CheckDaysPcp": sii.CheckDaysPcp = (int)SiteParVals[SiteOveride][sitevalName]; break;
                                case "TempSum": sii.TempSum = SiteParVals[SiteOveride][sitevalName]; break;
                                case "TempThr": sii.TempThr = SiteParVals[SiteOveride][sitevalName]; break;
                                case "PcpSum": sii.PcpSum = SiteParVals[SiteOveride][sitevalName]; break;

                                //Debug
                                case "MinSowingDate": sii.MinSowingDate = SiteParVals[SiteOveride][sitevalName]; break;
                                case "MaxSowingDate": sii.MaxSowingDate = SiteParVals[SiteOveride][sitevalName]; break;
                                //Debug

                                default: throw new Exception("Regular site parameter to override unknown");

                                    #endregion

                            }
                        }
                    }
                }
            }

            #endregion


            #endregion

            #region Management

            #region Regular parameters

            if (ManParVals != null && ManParVals.Count() > 0)
            {
                foreach (string ManOverride in ManParVals.Keys)
                {
                    foreach (string manvalName in ManParVals[ManOverride].Keys)
                    {
                        if (ManOverride == miName)
                        {
                            switch (manvalName)
                            {
                                #region Override
                                case "StopAtHarvest": mi.StopAtHarvest = ManParVals[ManOverride][manvalName]; break;
                                case "StopAtMaturityToo": mi.StopAtMaturityToo = ManParVals[ManOverride][manvalName]; break;
                                case "MaxDurationDays": mi.MaxDurationDays = (int)ManParVals[ManOverride][manvalName]; break;
                                case "HarvestDate": mi.HarvestDate = ManParVals[ManOverride][manvalName]; break;
                                case "StartBefSow": mi.StartBefSow = ManParVals[ManOverride][manvalName]; break;
                                case "OptionStartSimulation": mi.OptionStartSimulation = ManParVals[ManOverride][manvalName]; break;
                                case "NbDays2SowWin": mi.NbDays2SowWin = (int)ManParVals[ManOverride][manvalName]; break;
                                case "DateStartSimulation": mi.DateStartSimulation = ManParVals[ManOverride][manvalName]; break;

                                case "SkipDays": mi.SkipDays = ManParVals[ManOverride][manvalName]; break;
                                case "CheckDaysTemp": mi.CheckDaysTemp = ManParVals[ManOverride][manvalName]; break;
                                case "CheckDaysPcp": mi.CheckDaysPcp = ManParVals[ManOverride][manvalName]; break;
                                case "CheckDepth": mi.CheckDepth = ManParVals[ManOverride][manvalName]; break;
                                case "CumPcpThr": mi.CumPcpThr = ManParVals[ManOverride][manvalName]; break;
                                case "SoilMoistThr": mi.SoilMoistThr = ManParVals[ManOverride][manvalName]; break;
                                case "TAveThr": mi.TAveThr = ManParVals[ManOverride][manvalName]; break;
                                case "TMinThr": mi.TMinThr = ManParVals[ManOverride][manvalName]; break;
                                case "SoilWorkabThr": mi.SoilWorkabThr = ManParVals[ManOverride][manvalName]; break;
                                case "TargetFertileShootNumber": mi.TargetFertileShootNumber = ManParVals[ManOverride][manvalName]; break;
                                case "SowingDensity": mi.SowingDensity = ManParVals[ManOverride][manvalName]; break;
                                case "TotalNApplication": mi.TotalNApplication = ManParVals[ManOverride][manvalName]; break;
                                case "NTrendBaseYear": mi.NTrendBaseYear = ManParVals[ManOverride][manvalName]; break;
                                case "NTrendSlope": mi.NTrendSlope = ManParVals[ManOverride][manvalName]; break;
                                case "CO2TrendBaseYear": mi.CO2TrendBaseYear = ManParVals[ManOverride][manvalName]; break;
                                case "CO2TrendSlope": mi.CO2TrendSlope = ManParVals[ManOverride][manvalName]; break;
                                case "NNIThreshold": mi.NNIThreshold = ManParVals[ManOverride][manvalName]; break;
                                case "NNIMultiplier": mi.NNIMultiplier = ManParVals[ManOverride][manvalName]; break;
                                case "CumPcpThrN": mi.CumPcpThrN = ManParVals[ManOverride][manvalName]; break;
                                case "CheckDaysPcpN": mi.CheckDaysPcpN = ManParVals[ManOverride][manvalName]; break;
                                case "MaxPostponeN": mi.MaxPostponeN = ManParVals[ManOverride][manvalName]; break;
                                case "CO2": mi.CO2 = ManParVals[ManOverride][manvalName]; break;
                                case "SoilWaterDeficit": mi.SoilWaterDeficit = ManParVals[ManOverride][manvalName]; break;
                                case "TotalNi": mi.TotalNi = ManParVals[ManOverride][manvalName]; break;
                                case "TopNi": mi.TopNi = ManParVals[ManOverride][manvalName]; break;
                                case "MidNi": mi.MidNi = ManParVals[ManOverride][manvalName]; break;
                                case "NitrateFrac": mi.NitrateFrac = ManParVals[ManOverride][manvalName]; break;
                                case "AverageDMaom": mi.AverageDMaom = ManParVals[ManOverride][manvalName]; break;
                                case "CarbonContentAOM": mi.CarbonContentAOM = ManParVals[ManOverride][manvalName]; break;
                                case "IsohumicCoeff": mi.IsohumicCoeff = ManParVals[ManOverride][manvalName]; break;
                                case "MinC": mi.MinC = ManParVals[ManOverride][manvalName]; break;
                                case "CtoNaom": mi.CtoNaom = ManParVals[ManOverride][manvalName]; break;
                                case "ObservedGrainNumber": mi.ObservedGrainNumber = ManParVals[ManOverride][manvalName]; break;

                                case "IsSowDateEstimate": mi.IsSowDateEstimate = ManParVals[ManOverride][manvalName]; break;
                                case "DoRelax": mi.DoRelax = ManParVals[ManOverride][manvalName]; break;
                                case "IsTotalNitrogen": mi.IsTotalNitrogen = ManParVals[ManOverride][manvalName]; break;
                                case "IsNTrendApplied": mi.IsNTrendApplied = ManParVals[ManOverride][manvalName]; break;
                                case "IsCO2TrendApplied": mi.IsCO2TrendApplied = ManParVals[ManOverride][manvalName]; break;
                                case "IsNNIUsed": mi.IsNNIUsed = ManParVals[ManOverride][manvalName]; break;
                                case "IsCheckPcpN": mi.IsCheckPcpN = ManParVals[ManOverride][manvalName]; break;
                                case "IsWDinPerc": mi.IsWDinPerc = ManParVals[ManOverride][manvalName]; break;
                                case "OMAdded": mi.OMAdded = ManParVals[ManOverride][manvalName]; break;
                                case "AutoIrrigAtSow": mi.AutoIrrigAtSow = ManParVals[ManOverride][manvalName]; break;
                                case "AutoIrrigAfterEmergence": mi.AutoIrrigAfterEmergence = ManParVals[ManOverride][manvalName]; break;
                                case "SoilWatDefThrSow": mi.SoilWatDefThrSow = ManParVals[ManOverride][manvalName]; break;
                                case "SoilDepthSow": mi.SoilDepthSow = ManParVals[ManOverride][manvalName]; break;
                                case "TargetWatDefSow": mi.TargetWatDefSow = ManParVals[ManOverride][manvalName]; break;
                                case "TranspRatioThr": mi.TranspRatioThr = ManParVals[ManOverride][manvalName]; break;
                                case "SoilWatDefThrEme": mi.SoilWatDefThrEme = ManParVals[ManOverride][manvalName]; break;
                                case "TargetWatDefEme": mi.TargetWatDefEme = ManParVals[ManOverride][manvalName]; break;
                                case "MinIrrigation": mi.MinIrrigation = ManParVals[ManOverride][manvalName]; break;
                                case "MaxIrrigation": mi.MaxIrrigation = ManParVals[ManOverride][manvalName]; break;
                                case "PotTranspIrrEme": mi.PotTranspIrrEme = ManParVals[ManOverride][manvalName]; break;
                                case "RootingZoneIrrEme": mi.RootingZoneIrrEme = ManParVals[ManOverride][manvalName]; break;
                                case "SoilDepthEme": mi.SoilDepthEme = ManParVals[ManOverride][manvalName]; break;
                                case "SoilDepthThrEme": mi.SoilDepthThrEme = ManParVals[ManOverride][manvalName]; break;

                                case "SowingDepth": mi.SowingDepth = ManParVals[ManOverride][manvalName]; break;

                                case "SowingDate": mi.SowingDate = ManParVals[ManOverride][manvalName]; break;

                                case "Species": mi.Species = ManParVals[ManOverride][manvalName]; break;
                                case "ResiduesType":
                                    {

                                        switch ((string)ManParVals[ManOverride][manvalName])
                                        {

                                            case "Mature_Crops": mi.AOMName = AOMName.Mature_Crops; break;
                                            case "Catch_Crops": mi.AOMName = AOMName.Catch_Crops; break;
                                            case "Manure": mi.AOMName = AOMName.Manure; break;
                                        }
                                        break;
                                    }

                                case "Residues":
                                    {

                                        switch ((string)ManParVals[ManOverride][manvalName])
                                        {

                                            case "Cereal_Straw": mi.Residues = Residues.Cereal_Straw; break;
                                            case "Sugarbeet": mi.Residues = Residues.Sugarbeet; break;
                                            case "Grain_maize": mi.Residues = Residues.Grain_maize; break;
                                            case "Soybean": mi.Residues = Residues.Soybean; break;
                                            case "Proteaginous_pea": mi.Residues = Residues.Proteaginous_pea; break;
                                            case "Rapeseed": mi.Residues = Residues.Rapeseed; break;
                                            case "Wheat__Rye": mi.Residues = Residues.Wheat__Rye; break;
                                            case "Mustard": mi.Residues = Residues.Mustard; break;
                                            case "Phacelia": mi.Residues = Residues.Phacelia; break;
                                            case "Radish__Oil_seed": mi.Residues = Residues.Radish__Oil_seed; break;
                                            case "Ryegrass": mi.Residues = Residues.Ryegrass; break;
                                            case "Bovine_manure": mi.Residues = Residues.Bovine_manure; break;
                                            case "Ovine_manure": mi.Residues = Residues.Ovine_manure; break;

                                        }
                                        break;
                                    }
                                default: throw new Exception("Regular Managment parameter to override unknown");

                                    #endregion

                            }
                        }
                    }
                }
            }

            #endregion

            #region Management by date

            if (ManByDate != null && ManByDate.Count() > 0)
            {
                foreach (string ManOverride in ManByDate.Keys)
                {
                    foreach (DateTime mandate in ManByDate[ManOverride].Keys)
                    {
                        if (ManOverride == miName)
                        {

                            FertilizerName fertn = new FertilizerName();

                            dynamic[] parBD = ManByDate[ManOverride][mandate];


                            switch ((string)parBD[0])
                            {
                                case "Ammonium_Nitrate": fertn = FertilizerName.Ammonium_Nitrate; break;
                                case "Urea_Ammonium_Nitrate": fertn = FertilizerName.Urea_Ammonium_Nitrate; break;
                                case "Urea": fertn = FertilizerName.Urea; break;
                                case "Anhydrous_Ammonia": fertn = FertilizerName.Anhydrous_Ammonia; break;
                                case "Ammonium_Sulfate": fertn = FertilizerName.Ammonium_Sulfate; break;
                                case "Ammonium_Phosphate": fertn = FertilizerName.Ammonium_Phosphate; break;
                                case "Calcium_Nitrate": fertn = FertilizerName.Calcium_Nitrate; break;
                                case "None":
                                    {
                                        fertn = FertilizerName.Ammonium_Nitrate;
                                        parBD[1] = 0.0;
                                        break;

                                    }
                                default: throw new Exception("Fertilizer name to override unknown, use \"None\" if no fertilizer is added");
                            }


                            DateApplication OverrideDA = new DateApplication(mandate, parBD[2], parBD[1], fertn);

                            bool isDateInApp = false;
                            int indexprev = -1;
                            int indexnext = 0;

                            foreach (DateApplication DA in mi.DateApplications)
                            {
                                if (DA.Date == OverrideDA.Date)
                                {
                                    DA.Water = OverrideDA.Water;
                                    DA.Nitrogen = OverrideDA.Nitrogen;
                                    DA.FertilizerName = OverrideDA.FertilizerName;
                                    DA.AmmoniumFraction = DA.fertilizerList[fertn.ToString()];

                                    isDateInApp = true;
                                }

                            }

                            if (!isDateInApp)
                            {

                                foreach (DateApplication DA in mi.DateApplications)
                                {
                                    if (OverrideDA.Date.CompareTo(DA.Date) > 0) indexprev = mi.DateApplications.IndexOf(DA);
                                }
                                indexnext = indexprev + 1;


                                OverrideDA.AmmoniumFraction = OverrideDA.fertilizerList[fertn.ToString()];
                                if (mi.DateApplications.Count > indexnext) mi.DateApplications.Insert(indexnext, OverrideDA);
                                else mi.DateApplications.Add(OverrideDA);
                            }
                        }
                    }
                }
            }

            #endregion

            #region Management By GrowthStage

            if (ManByGS != null && ManByGS.Count() > 0)
            {
                foreach (string ManOverride in ManByGS.Keys)
                {
                    foreach (string mangs in ManByGS[ManOverride].Keys)
                    {
                        if (ManOverride == miName)
                        {

                            // the stage by its name in the management's stage calendar, and its place in it
                            string mangsc = mangs;
                            int index = ManagementStages.Index(mi, mangs);
                            if (index < 0 && mangs != "Unknown") throw new Exception("Growth Stage Not Found");

                            FertilizerName fertn = new FertilizerName();

                            dynamic[] parGS = ManByGS[ManOverride][mangs];


                            switch ((string)parGS[0])
                            {
                                case "Ammonium_Nitrate": fertn = FertilizerName.Ammonium_Nitrate; break;
                                case "Urea_Ammonium_Nitrate": fertn = FertilizerName.Urea_Ammonium_Nitrate; break;
                                case "Urea": fertn = FertilizerName.Urea; break;
                                case "Anhydrous_Ammonia": fertn = FertilizerName.Anhydrous_Ammonia; break;
                                case "Ammonium_Sulfate": fertn = FertilizerName.Ammonium_Sulfate; break;
                                case "Ammonium_Phosphate": fertn = FertilizerName.Ammonium_Phosphate; break;
                                case "Calcium_Nitrate": fertn = FertilizerName.Calcium_Nitrate; break;
                                case "None":
                                    {
                                        fertn = FertilizerName.Ammonium_Nitrate;
                                        parGS[1] = 0.0;
                                        break;

                                    }
                                default: throw new Exception("Fertilizer name to override unknown, use \"None\" if no fertilizer is added");
                            }


                            GrowthStageApplication OverrideGS = new GrowthStageApplication(mangsc, parGS[2], parGS[1], fertn);

                            bool isDateInApp = false;

                            foreach (GrowthStageApplication GS in mi.GrowthStageApplications)
                            {
                                if (GS.GrowthStage == OverrideGS.GrowthStage)
                                {
                                    GS.Water = OverrideGS.Water;
                                    GS.Nitrogen = OverrideGS.Nitrogen;
                                    GS.FertilizerName = OverrideGS.FertilizerName;
                                    GS.AmmoniumFraction = GS.fertilizerList[fertn.ToString()];

                                    isDateInApp = true;
                                }

                            }

                            if (!isDateInApp)
                            {

                                int indexl = 0;
                                int indexinsert = -1;

                                foreach (GrowthStageApplication GS in mi.GrowthStageApplications)
                                {

                                    indexl = ManagementStages.Index(mi, GS.GrowthStage);

                                    if (index > indexl) indexinsert = mi.GrowthStageApplications.IndexOf(GS);
                                }

                                indexinsert += 1;

                                OverrideGS.AmmoniumFraction = OverrideGS.fertilizerList[fertn.ToString()];
                                if (mi.DateApplications.Count > indexinsert) mi.GrowthStageApplications.Insert(indexinsert, OverrideGS);
                                else mi.GrowthStageApplications.Add(OverrideGS);

                            }
                        }
                    }
                }
            }


            #endregion

            #endregion


            //}
            #endregion
        }
    }
}
