using System;
using System.Collections.Generic;
using System.Linq;
using Mosaic.Runs;

namespace Mosaic.Project
{
    ///<summary>
    ///Project helper methods.
    ///</summary>
    public static class ProjectHelper
    {

        #region Multi Runs

        ///<summary>
        ///Do all run as multi run.
        ///</summary>
        ///<param name="title">Title of the operation.</param>
        ///<param name="serialize">Serialize output.</param>
        ///<param name="dailyOutputSuffix">Sufix to add to the daily output file.</param>
        ///<param name="outputDirectory">Output directory.</param>
        public static void ForEachMultiRun(string title, bool serialize, string dailyOutputSuffix, string outputDirectory, IEnumerable<string> runToDisplay, IEnumerable<string> runToSkip,
            IEnumerable<string> varietySelected, bool showProgress, Dictionary<string, Dictionary<string, double>> VarietalPars,Dictionary<string, Dictionary<string, double>> NonVarietalPars,
            Dictionary<string, Dictionary<string, dynamic>> SoilParVals,
            Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers,
            Dictionary<string, Dictionary<string, dynamic>> SiteParVals,
            Dictionary<string, Dictionary<string, dynamic>> ManParVals, Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate, Dictionary<string, Dictionary<string, dynamic[]>> ManByGS,
            List<DateTime> OutputSelectedDates, string iToRun,int iRI)
        {

            ForEachMultiRun(title, serialize, dailyOutputSuffix, outputDirectory, (rimm, i, s, nv,v, sv, sl,siv,sm,mbd,mgs,dtp,ir,iri) =>
            {
                rimm.StepRun(s, i, nv, v, sv, sl, siv,sm, mbd, mgs, dtp, ir,iri);
                return false;
            }, runToDisplay, runToSkip, varietySelected, showProgress, VarietalPars, NonVarietalPars, 
               SoilParVals, SoilLayers, SiteParVals, ManParVals, ManByDate, ManByGS, OutputSelectedDates, iToRun,iRI);
        }

        ///<summary>
        ///Do all run as multi run.
        ///</summary>
        ///<param name="title">Title of the operation.</param>
        ///<param name="serialize">Serialize output.</param>
        ///<param name="dailyOutputSuffix">Suffix to add to the daily output file.</param>
        ///<param name="outputDirectory">Output directory override or null to let as it is in the run file.</param>
        ///<param name="doRunItemModeMulti">The action to perform on a given multi run item.</param>
        ///<param name="runToDisplay">The name of the run to skip.</param>
        ///<param name="varietySelected">The variety selected.</param>
        public static void ForEachMultiRun(string title, bool serialize, string dailyOutputSuffix, string outputDirectory,
                                            Func<RunItemModeMulti, int, bool, Dictionary<string, Dictionary<string, double>>, 
                                                                   Dictionary<string, Dictionary<string, double>>,
                                                                   Dictionary<string, Dictionary<string, dynamic>>,
                                                                   Dictionary<string, Dictionary<int, Dictionary<string, double>>>,
                                                                   Dictionary<string, Dictionary<string, dynamic>>,
                                                                   Dictionary<string, Dictionary<string, dynamic>>, Dictionary<string, Dictionary<DateTime, dynamic[]>>,
                                                                   Dictionary<string, Dictionary<string, dynamic[]>>,List<DateTime>,  string,int, bool> doRunItemModeMulti,
                                            IEnumerable<string> runToDisplay, IEnumerable<string> runToSkip, IEnumerable<string> varietySelected,bool showProgress, 
                                            Dictionary<string, Dictionary<string, double>> VarietalPars, Dictionary<string, Dictionary<string, double>> NonVarietalPars,
                                            Dictionary<string, Dictionary<string, dynamic>> SoilParVals,
                                            Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers,
                                            Dictionary<string, Dictionary<string, dynamic>> SiteParVals,
                                            Dictionary<string, Dictionary<string, dynamic>> ManParVals,
                                            Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate, Dictionary<string, Dictionary<string, dynamic[]>> ManByGS, List<DateTime> OutputSelectedDates, string iToRun,int iRI)    
        {
            if (showProgress) Console.WriteLine(title);
            var varietySelectedCount = varietySelected != null ? varietySelected.Count() : 0;
            foreach (var runItem in ProjectFile.This.FileContainer.RunFile.Items) // Iterates over all run items.
            {
                if (showProgress) Console.Write("{0,20}", runItem.Name);
                if ( (runToDisplay != null && !runToDisplay.Contains(runItem.Name) && runToDisplay.Count()>0) || (runToSkip != null && runToSkip.Contains(runItem.Name) && runToSkip.Count() > 0)) // Skip run if its name appears in runToSkip
                {
                    if (showProgress) Console.WriteLine(" skipped");
                    continue;
                }

                var multiRun = runItem.Multi; // Get the multi run defintion of this run item.

                int iSave = 0;
                iRI = 0;
                // Save multi run definition.
                var orginalDailyOutputPattern = multiRun.DailyOutputPattern;
                var originalOutputDirectory = multiRun.OutputDirectory;
                try
                {
                    // Modify multi run definition.
                    multiRun.DailyOutputPattern += dailyOutputSuffix;
                    if (!string.IsNullOrEmpty(outputDirectory))
                    {
                        multiRun.OutputDirectory = outputDirectory;
                    }

                    // Run all multi run items
                    var nbRun = multiRun.InitRun(serialize);
                    if (showProgress) Console.Write(" [");
                    for (var i = 0; i < nbRun; /*++*/i++)
                    {
                        iSave = i; iRI = i;

                        var varietyName = multiRun.MultiRuns[i].VarietyItem;
                        if (varietySelectedCount > 0 && !varietySelected.Contains(varietyName)) 
                            continue; // Skip variety if its name doesn't appear in varietySelected.
                        
                        if (multiRun.MultiRuns[i].RunIDAgMip != iToRun && iToRun != "" && iToRun != null)
                            continue;
                        if (multiRun.MultiRuns[i].RunIDAgMip == iToRun && iToRun != "" && iToRun != null)
                        {
                            iRI = i; iSave = 0;
                        }

                        var skipped = doRunItemModeMulti(multiRun, iSave,  serialize, VarietalPars, NonVarietalPars, SoilParVals, SoilLayers, SiteParVals, ManParVals, ManByDate, ManByGS, OutputSelectedDates,  iToRun, iRI);
                        if (!skipped && showProgress) Console.Write(".");
                    }
                    multiRun.EndRun(serialize);
                    if (serialize) multiRun.ExportRun();
                }
                finally
                {
                    // Restore multi run defintion
                    multiRun.DailyOutputPattern = orginalDailyOutputPattern;
                    multiRun.OutputDirectory = originalOutputDirectory;
                }

                // run done.
                if (showProgress) Console.WriteLine("]");
            }
            if (showProgress) Console.WriteLine();
        }

        #endregion

        #region Sensitivity Runs

        public static void ForEachSensRun(string title, bool serialize, string dailyOutputSuffix, string outputDirectory, IEnumerable<string> runToDisplay, IEnumerable<string> runToSkip,
                                          bool showProgress, List<string> SkipOverrideForRuns, Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis,List<DateTime> DateToPrint)
        {

            ForEachSensRun(title, serialize, dailyOutputSuffix, outputDirectory, (rimm, i, s, nv, v, sv, sl, siv, sm, mbd, mgs, dtp) =>
            {
                rimm.StepRun(s, i, nv, v, sv, sl, siv, sm, mbd, mgs, dtp);
                return false;
            }, runToDisplay, runToSkip, showProgress, SkipOverrideForRuns, SensAnlysis, DateToPrint);
        }

        public static void ForEachSensRun(string title, bool serialize, string dailyOutputSuffix, string outputDirectory,
                                            Func<RunItemModeSensitivity, int, bool, Dictionary<string, Dictionary<string, double>>,
                                                                   Dictionary<string, Dictionary<string, double>>,
                                                                   Dictionary<string, Dictionary<string, dynamic>>,
                                                                   Dictionary<string, Dictionary<int, Dictionary<string, double>>>,
                                                                   Dictionary<string, Dictionary<string, dynamic>>,
                                                                   Dictionary<string, Dictionary<string, dynamic>>, Dictionary<string, Dictionary<DateTime, dynamic[]>>,
                                                                   Dictionary<string, Dictionary<string, dynamic[]>>, List<DateTime>, 
                                                                    bool> doRunItemModeSensi, IEnumerable<string> runToDisplay,
                                            IEnumerable<string> runToSkip, bool showProgress, List<string> SkipOverrideForRuns,
                                            Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis, List<DateTime> DateToPrint)
        {
            if (showProgress) Console.WriteLine(title);
            foreach (var runItem in ProjectFile.This.FileContainer.RunFile.Items) // Iterates over all run items.
            {
                if (showProgress) Console.Write("{0,20}", runItem.Name);
                if ((runToDisplay != null && !runToDisplay.Contains(runItem.Name) && runToDisplay.Count() > 0) || (runToSkip != null && runToSkip.Contains(runItem.Name) && runToSkip.Count() > 0))  // Skip run if its name appears in runToSkip
                {
                    if (showProgress) Console.WriteLine(" skipped");
                    continue;
                }

                var multiSens = runItem.Sensitivity; // Get the multi run defintion of this run item.

                // Save multi run definition.
                var orginalDailyOutputPattern = multiSens.DailyOutputPattern;
                var originalOutputDirectory = multiSens.OutputDirectory;
                try
                {
                    // Modify multi run definition.
                    multiSens.DailyOutputPattern += dailyOutputSuffix;
                    if (!string.IsNullOrEmpty(outputDirectory))
                    {
                        multiSens.OutputDirectory = outputDirectory;
                    }

                    // Run all multi run items
                    var nbRun = multiSens.InitRun(serialize, SensAnlysis);
                    if (showProgress) Console.Write(" [");
                    for (var i = 0; i < nbRun; ++i)
                    {
                        //Debug
                        var skipped = doRunItemModeSensi(multiSens, i, serialize, null, null, null, null, null, null, null, null, DateToPrint);
                        if (!skipped && showProgress) Console.Write(".");
                    }
                    multiSens.EndRun(serialize);
                    if (serialize) multiSens.ExportRun();
                }
                finally
                {
                        // Restore multi run defintion
                        multiSens.DailyOutputPattern = orginalDailyOutputPattern;
                        multiSens.OutputDirectory = originalOutputDirectory;
                }

                // run done.
                if (showProgress) Console.WriteLine("]");
            }
            if (showProgress) Console.WriteLine();
        }
        
        #endregion
    }
}