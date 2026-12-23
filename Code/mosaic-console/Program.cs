using System;
using System.IO;
using System.Linq;
using Mosaic.Project;
using System.Xml;
using System.Xml.Serialization;
using System.Collections.Generic;
using Microsoft.CSharp.RuntimeBinder;

namespace Mosaic.CommandLine
{
    class Program
    {
        private const string OutputSingleRunOption = "/OutputSingleRun";
        private const string ShowProgressOption = "/ShowProgress";
        private const string NoOutputSingleRunOption = "/NoOutputSingleRun";
        private const string NoShowProgressOption = "/NoShowProgress";



        private static bool OutputDailyFiles = false;
        private static bool ShowProgressSimu = false;
        private static string ProjectFilePath;
        private static string OutputPath;
        private static string iToRun;
        private static List<string> SkipOverrideForRuns;
        private static List<String> DisplayRuns;
        private static List<String> SkipRuns;
        private static Dictionary<string, Dictionary<string, double>> VarietalPars;
        private static Dictionary<string, Dictionary<string, double>> NonVarietalPars;
       
        private static Dictionary<string, Dictionary<string, dynamic>> SoilParVals;
        private static Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers;
        private static Dictionary<string, Dictionary<string, dynamic>> SiteParVals;
        private static Dictionary<string, Dictionary<string, dynamic>> ManParVals;
        private static Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate;
        private static Dictionary<string, Dictionary<string, dynamic[]>> ManByGS;
        /// <summary>The ICASA workbook to import (.xlsx), then the folder its project is made in.</summary>
        private static string InputACEFile;
        private static string ProjectFolderPath;
        private static bool ByPassTranslation;
        private static bool ByPassSimulation;
        private static bool isTranslatorQuiet;
        private static Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis;
        private static bool isSensAnalysis;
        private static List<DateTime> OutputSelectedDates;
        private static string sensMode;

        private static string OptionalProjectFileName;//
        private static string ImportCropLibrary;
        private static string ImportParameterSet;
        private static string ImportReferenceVariety;
        private static bool ReplaceProject;
        private static string ImportModel;




        private const string Usage = """
            mosaic-console -sim <every step: true|false> <show progress: true|false> <project .experiment.json> [--OutPath <folder>]
                runs the treatments of a project
            mosaic-console -tran <ICASA workbook .xlsx> <quiet: true|false> <folder the project is made in> --model <model> [--replace]
                makes a project from an ICASA workbook
            mosaic-console -csv <output folder of a run>
                writes the tables of a run as CSV
            """;

        static void Main(string[] args)
        {

            try
            {
                if (args.Length == 0)
                {
                    Console.WriteLine(Usage);
                    Environment.ExitCode = 1;
                    return;
                }

                if (args.Length == 2 && args[0] == "-csv")
                {
                    foreach (var written in Mosaic.Outputs.Declared.TableFile.ToCsv(args[1])) Console.WriteLine(written);
                    return;
                }

                ReplaceProject = Array.IndexOf(args, IcasaImport.ReplaceOption) >= 0;
                args = Array.FindAll(args, a => a != IcasaImport.ReplaceOption);
                var model = Array.IndexOf(args, IcasaImport.ModelOption);
                if (model >= 0)
                {
                    if (model + 1 >= args.Length) throw new ArgumentException($"Error: {IcasaImport.ModelOption} takes the name of a model.");
                    ImportModel = args[model + 1];
                    args = args[..model].Concat(args[(model + 2)..]).ToArray();
                }

                if (args.Length == 1) GetArgumentsConfig(args, true);
                else GetArguments(args, false);


                if (!ByPassTranslation)
                {
                    var imported = IcasaImport.Run(new Mosaic.Import.Icasa.ImportOptions
                    {
                        Workbook = InputACEFile ?? "",
                        Folder = ProjectFolderPath ?? "",
                        // the project to simulate gives the imported one its name, when none is said
                        Name = ExperimentDocument.Stem(!string.IsNullOrWhiteSpace(OptionalProjectFileName) ? OptionalProjectFileName
                                                                : ByPassSimulation ? "" : ProjectFilePath ?? ""),
                        Model = ImportModel ?? "",
                        CropLibrary = ImportCropLibrary ?? "",
                        ParameterSet = ImportParameterSet ?? "",
                        ReferenceVariety = ImportReferenceVariety ?? "",
                    }, isTranslatorQuiet, ReplaceProject);
                    if (imported == null)
                    {
                        Environment.ExitCode = 1;
                        return;
                    }
                    ProjectFilePath = imported;
                }


                if (!ByPassSimulation)
                {

                    LoadProjectFile();

                    if (!isSensAnalysis)
                    {
                        RunProjectFile(SkipOverrideForRuns, VarietalPars, NonVarietalPars,  SoilParVals, SoilLayers, SiteParVals, ManParVals, ManByDate, ManByGS, OutputSelectedDates);
                    }
                    else
                    {
                        RunSensivityAnalysis(SkipOverrideForRuns, SensAnlysis, OutputSelectedDates);
                    }

                }

            }
            catch (Exception e)
            {
                // ToString, not Message: the message alone says "Index was out of range" and nothing
                // about where, which is exactly the information needed. The stack trace was being
                // caught and discarded here for every failure the tool has ever reported.
                // a script reads the code, not the text
                Environment.ExitCode = 1;
                Console.Write(e.ToString());
                Console.WriteLine();
                Console.WriteLine();
                Console.WriteLine("mosaic-console \"path to configuration file\"");
            }
}

        private static void GetArguments(string[] args, bool isConfigAlone)
        {


            int ishiftconf = 0;
            if (File.Exists(args[0])) ishiftconf++;

            switch (args[0 + ishiftconf])
            {
                case "-tran":
                    {
                        if (args.Length != 4 + ishiftconf) throw new ArgumentException("Error: the import takes 3 arguments: -tran <ICASA workbook .xlsx> <quiet: true|false> <folder the project is made in> --model <model> [--replace]");
                        else
                        {
                            ByPassSimulation = true;
                            ByPassTranslation = false;

                            InputACEFile = args[1 + ishiftconf];
                            isTranslatorQuiet = bool.Parse(args[2 + ishiftconf]);
                            ProjectFolderPath = args[3 + ishiftconf];
                        }

                        break;
                    }

                case "-transimoverride":
                    {
                        if (args.Length < 6 + ishiftconf) throw new ArgumentException("Error: for translation and simulation override at least 7 arguments are necessary. See documentation.");
                        else
                        {
                            DisplayRuns = null;
                            SkipRuns = null;
                            OutputSelectedDates = null;
                            SkipOverrideForRuns = null;

                            ManParVals = null;
                            SiteParVals = null;
                            SoilParVals = null;
                            NonVarietalPars = null;
                            VarietalPars = null;
                            SoilLayers = null;
                            ManByDate = null;
                            ManByGS = null;

                            GetArgumentsConfig(args, isConfigAlone, false);

                            ByPassSimulation = false;
                            ByPassTranslation = false;
                            isSensAnalysis = false;

                            InputACEFile = args[1 + ishiftconf];
                            isTranslatorQuiet = bool.Parse(args[2 + ishiftconf]);
                            ProjectFolderPath = args[3 + ishiftconf];


                            OutputDailyFiles = bool.Parse(args[4 + ishiftconf]);
                            ShowProgressSimu = !isTranslatorQuiet;
                            ProjectFilePath = args[5 + ishiftconf];

                            List<Dictionary<string, Dictionary<string, double>>> ListVarietalPars = new List<Dictionary<string, Dictionary<string, double>>>();
                            List<Dictionary<string, Dictionary<string, double>>> ListNonVarietalPars = new List<Dictionary<string, Dictionary<string, double>>>();
                            List<Dictionary<string, Dictionary<string, dynamic>>> ListSoilParVals = new List<Dictionary<string, Dictionary<string, dynamic>>>();
                            List<Dictionary<string, Dictionary<string, dynamic>>> ListSiteParVals = new List<Dictionary<string, Dictionary<string, dynamic>>>();
                            List<Dictionary<string, Dictionary<string, dynamic>>> ListManParVals = new List<Dictionary<string, Dictionary<string, dynamic>>>();

                            for (int i = 6 + ishiftconf; i < args.Length; i++)
                            {
                                int j = i + 1;
                                int k = j + 1;

                                if (args[i] == "+Dates")
                                {
                                    OutputSelectedDates = new List<DateTime>();
                                    int l = i + 1;
                                    while (args[l] != "Dates+") { OutputSelectedDates.Add(DateTime.Parse(args[l])); l++; }
                                }

                                if (args[i] == "--Var") ListVarietalPars.Add(FillDicCrop(j, k, args));

                                if (args[i] == "--NonVar") ListNonVarietalPars.Add(FillDicCrop(j, k, args));


                                if (args[i] == "--Soil") ListSoilParVals.Add(FillDicDyn(j, k, args));

                                if (args[i] == "--Site") ListSiteParVals.Add(FillDicDyn(j, k, args));

                                if (args[i] == "--Man") ListManParVals.Add(FillDicDyn(j, k, args));


                            }



                            Dictionary<string, Dictionary<string, double>> VarietalParsConsLine = MergeDictDouble(ListVarietalPars);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in VarietalParsConsLine.Keys)
                                {
                                    if (!VarietalPars.ContainsKey(k)) VarietalPars.Add(k, VarietalParsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in VarietalParsConsLine[k].Keys)
                                        {
                                            try { VarietalPars[k].Add(s, VarietalParsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else VarietalPars = VarietalParsConsLine;


                            Dictionary<string, Dictionary<string, double>> NonVarietalParsConsLine = MergeDictDouble(ListNonVarietalPars);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in NonVarietalParsConsLine.Keys)
                                {
                                    if (!NonVarietalPars.ContainsKey(k)) NonVarietalPars.Add(k, NonVarietalParsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in NonVarietalParsConsLine[k].Keys)
                                        {
                                            try { NonVarietalPars[k].Add(s, NonVarietalParsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else NonVarietalPars = NonVarietalParsConsLine;


                           

                            Dictionary<string, Dictionary<string, dynamic>> SoilParValsConsLine = MergeDictDyn(ListSoilParVals);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in SoilParValsConsLine.Keys)
                                {
                                    if (!SoilParVals.ContainsKey(k)) SoilParVals.Add(k, SoilParValsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in SoilParValsConsLine[k].Keys)
                                        {
                                            try { SoilParVals[k].Add(s, SoilParValsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else SoilParVals = SoilParValsConsLine;


                            Dictionary<string, Dictionary<string, dynamic>> SiteParValsConsLine = MergeDictDyn(ListSiteParVals);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in SiteParValsConsLine.Keys)
                                {
                                    if (!SiteParVals.ContainsKey(k)) SiteParVals.Add(k, SiteParValsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in SiteParValsConsLine[k].Keys)
                                        {
                                            try { SiteParVals[k].Add(s, SiteParValsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else SiteParVals = SiteParValsConsLine;


                            Dictionary<string, Dictionary<string, dynamic>> ManParValsConsLine = MergeDictDyn(ListManParVals);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in ManParValsConsLine.Keys)
                                {
                                    if (!ManParVals.ContainsKey(k)) ManParVals.Add(k, ManParValsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in ManParValsConsLine[k].Keys)
                                        {
                                            try { ManParVals[k].Add(s, ManParValsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else ManParVals = ManParValsConsLine;
                        }
                        break;
                    }
                case "-transimsens":
                    {
                        if (args.Length < 7 + ishiftconf) throw new ArgumentException("Error: for translation and sensitivity simulation at least 8 arguments are necessary. See documentation.");
                        else
                        {
                            DisplayRuns = null;
                            SkipRuns = null;
                            OutputSelectedDates = null;
                            SkipOverrideForRuns = null;

                            GetArgumentsConfig(args, isConfigAlone, true);

                            ByPassSimulation = false;
                            ByPassTranslation = false;
                            isSensAnalysis = true;

                            InputACEFile = args[1 + ishiftconf];
                            isTranslatorQuiet = bool.Parse(args[2 + ishiftconf]);
                            ProjectFolderPath = args[3 + ishiftconf];


                            OutputDailyFiles = bool.Parse(args[4 + ishiftconf]);
                            ShowProgressSimu = !isTranslatorQuiet;
                            ProjectFilePath = args[5 + ishiftconf];


                            if (ishiftconf == 0) sensMode = args[6 + ishiftconf];

                            for (int i = 7 + ishiftconf; i < args.Length; i++)
                            {
                                if (args[i] == "+Dates")
                                {
                                    OutputSelectedDates = new List<DateTime>();
                                    int l = i + 1;
                                    while (args[l] != "Dates+") { OutputSelectedDates.Add(DateTime.Parse(args[l])); l++; }
                                }
                            }

                            if (sensMode != "Vector")
                            {
                                foreach (string k in SensAnlysis.Keys)
                                {
                                    if (!SensAnlysis.ContainsKey(k)) SensAnlysis.Add(sensMode, FillSens(8 + ishiftconf, args));
                                    else
                                    {
                                        foreach (string s in FillSens(8 + ishiftconf, args).Keys)
                                        {
                                            try { SensAnlysis[k].Add(s, FillSens(8 + ishiftconf, args)[s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }
                                    }
                                }

                            }
                            else {

                                foreach (string k in SensAnlysis.Keys)
                                {
                                    if (!SensAnlysis.ContainsKey(k)) SensAnlysis.Add(sensMode, FillSensVector(8 + ishiftconf, args));
                                    else
                                    {
                                        foreach (string s in FillSensVector(8 + ishiftconf, args).Keys)
                                        {
                                            try { SensAnlysis[k].Add(s, FillSensVector(8 + ishiftconf, args)[s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }
                                    }
                                }

                            }

                            break;
                        }
                    }

                case "-simoverride":
                    {
                        if (args.Length < 4 + ishiftconf) throw new ArgumentException("Error: for simulation override at least 7 arguments are mandatory. See documentation.");
                        else
                        {
                            DisplayRuns = null;
                            SkipRuns = null;
                            OutputSelectedDates = null;
                            SkipOverrideForRuns = null;

                            ManParVals = null;
                            SiteParVals = null;
                            SoilParVals = null;
                            NonVarietalPars = null;
                            VarietalPars = null;
                            SoilLayers = null;
                            ManByDate = null;
                            ManByGS = null;

                            GetArgumentsConfig(args, isConfigAlone, false);

                            ByPassSimulation = false;
                            ByPassTranslation = true;
                            isSensAnalysis = false;

                            OutputDailyFiles = bool.Parse(args[1 + ishiftconf]);
                            ShowProgressSimu = bool.Parse(args[2 + ishiftconf]);
                            ProjectFilePath = args[3 + ishiftconf];

                            List<Dictionary<string, Dictionary<string, double>>> ListVarietalPars = new List<Dictionary<string, Dictionary<string, double>>>();
                            List<Dictionary<string, Dictionary<string, double>>> ListNonVarietalPars = new List<Dictionary<string, Dictionary<string, double>>>();
                            List<Dictionary<string, Dictionary<string, dynamic>>> ListSoilParVals = new List<Dictionary<string, Dictionary<string, dynamic>>>();
                            List<Dictionary<string, Dictionary<string, dynamic>>> ListSiteParVals = new List<Dictionary<string, Dictionary<string, dynamic>>>();
                            List<Dictionary<string, Dictionary<string, dynamic>>> ListManParVals = new List<Dictionary<string, Dictionary<string, dynamic>>>();
                            List<Dictionary<string, Dictionary<string, dynamic[]>>> ListManbyGParVals = new List<Dictionary<string, Dictionary<string, dynamic[]>>>();
                            List<Dictionary<string, Dictionary<int, Dictionary<string, double>>>> ListSoilbyLParVals = new List<Dictionary<string, Dictionary<int, Dictionary<string, double>>>>();

                            for (int i = 4 + ishiftconf; i < args.Length; i++)
                            {
                                int j = i + 1;
                                int k = j + 1;

                                if (args[i] == "+Dates")
                                {
                                    OutputSelectedDates = new List<DateTime>();
                                    int l = i + 1;
                                    while (args[l] != "Dates+") { OutputSelectedDates.Add(DateTime.Parse(args[l])); l++; }
                                }

                                if (args[i] == "--Var") ListVarietalPars.Add(FillDicCrop(j, k, args));

                                if (args[i] == "--NonVar") ListNonVarietalPars.Add(FillDicCrop(j, k, args));


                                if (args[i] == "--Soil") ListSoilParVals.Add(FillDicDyn(j, k, args));

                                if (args[i] == "--SoilByL") ListSoilbyLParVals.Add(FillDicSoilL(j, k, args));

                                if (args[i] == "--Site") ListSiteParVals.Add(FillDicDyn(j, k, args));

                                if (args[i] == "--Man") ListManParVals.Add(FillDicDyn(j, k, args));

                                if (args[i] == "--ManByGS") ListManbyGParVals.Add(FillDicManGS(j, k, args));

                                if (args[i] == "--Run")
                                {
                                    DisplayRuns = new List<string>();
                                    int ir = i + 1;
                                    while (!args[ir].Contains("--")) {
                                        DisplayRuns.Add(args[ir]);
                                        try { args[ir + 1].Contains("--"); }
                                        catch(Exception e) { break; }
                                        ir++;
                                    }
                                }

                                if (args[i] == "--OutPath") OutputPath = args[i + 1];

                                if(args[i] == "--iRun") iToRun = args[i + 1];
                            }


                            Dictionary<string, Dictionary<int, Dictionary<string, double>>> ListSoilbyLConsLine = MergeDictSoliL(ListSoilbyLParVals);
                            
                            if (ishiftconf == 1)
                            {

                                foreach (string k in ListSoilbyLConsLine.Keys)
                                {
                                    if (!SoilLayers.ContainsKey(k)) SoilLayers.Add(k, ListSoilbyLConsLine[k]);
                                    else
                                    {
                                        foreach (int s in ListSoilbyLConsLine[k].Keys)
                                        {
                                            try { SoilLayers[k].Add(s, ListSoilbyLConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else SoilLayers = ListSoilbyLConsLine;


                            Dictionary<string, Dictionary<string, double>> VarietalParsConsLine = MergeDictDouble(ListVarietalPars);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in VarietalParsConsLine.Keys)
                                {
                                    if (!VarietalPars.ContainsKey(k)) VarietalPars.Add(k, VarietalParsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in VarietalParsConsLine[k].Keys)
                                        {
                                            try { VarietalPars[k].Add(s, VarietalParsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else VarietalPars = VarietalParsConsLine;


                            Dictionary<string, Dictionary<string, double>> NonVarietalParsConsLine = MergeDictDouble(ListNonVarietalPars);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in NonVarietalParsConsLine.Keys)
                                {
                                    if (!NonVarietalPars.ContainsKey(k)) NonVarietalPars.Add(k, NonVarietalParsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in NonVarietalParsConsLine[k].Keys)
                                        {
                                            try { NonVarietalPars[k].Add(s, NonVarietalParsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else NonVarietalPars = NonVarietalParsConsLine;


                           



                            Dictionary<string, Dictionary<string, dynamic>> SoilParValsConsLine = MergeDictDyn(ListSoilParVals);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in SoilParValsConsLine.Keys)
                                {
                                    if (!SoilParVals.ContainsKey(k)) SoilParVals.Add(k, SoilParValsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in SoilParValsConsLine[k].Keys)
                                        {
                                            try { SoilParVals[k].Add(s, SoilParValsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else SoilParVals = SoilParValsConsLine;


                            Dictionary<string, Dictionary<string, dynamic>> SiteParValsConsLine = MergeDictDyn(ListSiteParVals);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in SiteParValsConsLine.Keys)
                                {
                                    if (!SiteParVals.ContainsKey(k)) SiteParVals.Add(k, SiteParValsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in SiteParValsConsLine[k].Keys)
                                        {
                                            try { SiteParVals[k].Add(s, SiteParValsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else SiteParVals = SiteParValsConsLine;


                            Dictionary<string, Dictionary<string, dynamic>> ManParValsConsLine = MergeDictDyn(ListManParVals);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in ManParValsConsLine.Keys)
                                {
                                    if (!ManParVals.ContainsKey(k)) ManParVals.Add(k, ManParValsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in ManParValsConsLine[k].Keys)
                                        {
                                            try { ManParVals[k].Add(s, ManParValsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else ManParVals = ManParValsConsLine;

                            Dictionary<string, Dictionary<string, dynamic[]>> ManByGSParValsConsLine = MergeDictManByGS(ListManbyGParVals);

                            if (ishiftconf == 1)
                            {

                                foreach (string k in ManByGSParValsConsLine.Keys)
                                {
                                    if (!ManByGS.ContainsKey(k)) ManByGS.Add(k, ManByGSParValsConsLine[k]);
                                    else
                                    {
                                        foreach (string s in ManByGSParValsConsLine[k].Keys)
                                        {
                                            try { ManByGS[k].Add(s, ManByGSParValsConsLine[k][s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }

                                    }
                                }
                            }
                            else ManByGS = ManByGSParValsConsLine;
                        }
                        break;
                    }

                case "-simsens":
                    {
                        if (args.Length < 5 + ishiftconf) throw new ArgumentException("Error: for translation and sensitivity simulation at least 5 arguments are necessary. See documentation.");
                        else
                        {
                            DisplayRuns = null;
                            SkipRuns = null;
                            OutputSelectedDates = null;
                            SkipOverrideForRuns = null;

                            GetArgumentsConfig(args, isConfigAlone, true);

                            ByPassSimulation = false;
                            ByPassTranslation = true;
                            isSensAnalysis = true;


                            OutputDailyFiles = bool.Parse(args[1 + ishiftconf]);
                            ShowProgressSimu = bool.Parse(args[2 + ishiftconf]);
                            ProjectFilePath = args[3 + ishiftconf];


                            if (ishiftconf == 0) sensMode = args[4 + ishiftconf];

                            for (int i = 5 + ishiftconf; i < args.Length; i++)
                            {

                                if (args[i] == "+Dates")
                                {
                                    OutputSelectedDates = new List<DateTime>();
                                    int l = i + 1;
                                    while (args[l] != "Dates+") { OutputSelectedDates.Add(DateTime.Parse(args[l])); l++; }
                                }
                            }

                            if (sensMode != "Vector")
                            {
                                foreach (string k in SensAnlysis.Keys)
                                {
                                    if (!SensAnlysis.ContainsKey(k)) SensAnlysis.Add(sensMode, FillSens(8 + ishiftconf, args));
                                    else
                                    {
                                        foreach (string s in FillSens(8 + ishiftconf, args).Keys)
                                        {
                                            try { SensAnlysis[k].Add(s, FillSens(8 + ishiftconf, args)[s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }
                                    }
                                }

                            }
                            else
                            {

                                foreach (string k in SensAnlysis.Keys)
                                {
                                    if (!SensAnlysis.ContainsKey(k)) SensAnlysis.Add(sensMode, FillSensVector(8 + ishiftconf, args));
                                    else
                                    {
                                        foreach (string s in FillSensVector(8 + ishiftconf, args).Keys)
                                        {
                                            try { SensAnlysis[k].Add(s, FillSensVector(8 + ishiftconf, args)[s]); }
                                            catch (Exception e) { throw new ArgumentException("Error: Argument defined twice, one time in the Configuration File and one tim on the command line."); }
                                        }
                                    }
                                }

                            }

                            break;
                        }
                    }

                case "-sim":
                    {
                        DisplayRuns = null;
                        SkipRuns = null;
                        OutputSelectedDates = null;
                        SkipOverrideForRuns = null;

                        ManParVals = null;
                        SiteParVals = null;
                        SoilParVals = null;
                        NonVarietalPars = null;
                        VarietalPars = null;
                        SoilLayers = null;
                        ManByDate = null;
                        ManByGS = null;

                        GetArgumentsConfig(args, isConfigAlone, false);

                        ByPassSimulation = false;
                        ByPassTranslation = true;
                        isSensAnalysis = false;


                        OutputDailyFiles = bool.Parse(args[1 + ishiftconf]);
                        ShowProgressSimu = bool.Parse(args[2 + ishiftconf]);
                        ProjectFilePath = args[3 + ishiftconf];



                        for (int i = 4 + ishiftconf; i < args.Length; i++)
                        {
                            int j = i + 1;
                            int k = j + 1;

                            if (args[i] == "+Dates")
                            {
                                OutputSelectedDates = new List<DateTime>();
                                int l = i + 1;
                                while (args[l] != "Dates+") { OutputSelectedDates.Add(DateTime.Parse(args[l])); l++; }
                            }

                            if (args[i] == "--Run")
                            {
                                DisplayRuns = new List<string>();
                                int ir = i + 1;
                                while (!args[ir].Contains("--"))
                                {
                                    DisplayRuns.Add(args[ir]);
                                    try { args[ir + 1].Contains("--"); }
                                    catch (Exception e) { break; }
                                    ir++;
                                }
                            }

                            if (args[i] == "--OutPath") OutputPath = args[i + 1];

                            if (args[i] == "--iRun") iToRun = args[i + 1];

                        }

                        break;
                    }

                case "-transim":
                    {
                        DisplayRuns = null;
                        SkipRuns = null;
                        OutputSelectedDates = null;
                        SkipOverrideForRuns = null;

                        ManParVals = null;
                        SiteParVals = null;
                        SoilParVals = null;
                        NonVarietalPars = null;
                        VarietalPars = null;
                        SoilLayers = null;
                        ManByDate = null;
                        ManByGS = null;

                        GetArgumentsConfig(args, isConfigAlone, false);

                        ByPassSimulation = false;
                        ByPassTranslation = false;
                        isSensAnalysis = false;

                        InputACEFile = args[1 + ishiftconf];
                        isTranslatorQuiet = bool.Parse(args[2 + ishiftconf]);
                        ProjectFolderPath = args[3 + ishiftconf];

                        OutputDailyFiles = bool.Parse(args[4 + ishiftconf]);
                        ShowProgressSimu = !isTranslatorQuiet;
                        ProjectFilePath = args[5 + ishiftconf];


                        for (int i = 3 + ishiftconf; i < args.Length; i++)
                        {
                            int j = i + 1;
                            int k = j + 1;

                            if (args[i] == "+Dates")
                            {
                                OutputSelectedDates = new List<DateTime>();
                                int l = i + 1;
                                while (args[l] != "Dates+") { OutputSelectedDates.Add(DateTime.Parse(args[l])); l++; }
                            }

                        }

                        break;
                    }
            }
        }

        private static void GetArgumentsConfig(string[] args, bool isConfigAlone, bool getConfForSensAnalysis = false)
        {


            if (args.Length < 1 && isConfigAlone) throw new ArgumentException("mosaic-console must have a single argument: path to the configuration file to procceed. Or an explicit commad line");

            var fileConfig = args[0];
            if (!File.Exists(fileConfig) && isConfigAlone) throw new ArgumentException("mosaic-console argument must be a valid path to a MOSAIC project file.");
            else if (File.Exists(fileConfig))
            {

                ConfigFileItem conffii = Deserialize(fileConfig);

                if (isConfigAlone)
                {
                    ByPassSimulation = conffii.General_Config_Items.ByPassSimulation;
                    ByPassTranslation = conffii.General_Config_Items.ByPassTranslation;
                }
                else
                {
                    ByPassSimulation = false;
                    ByPassTranslation = true;
                }
                if (!ByPassTranslation)
                {
                    try
                    {
                        InputACEFile = conffii.ICASA_Import.InputACEFile;

                        isTranslatorQuiet = conffii.ICASA_Import.isTranslatorQuiet;

                        ProjectFolderPath = conffii.ICASA_Import.DefaultRefFolder;
                        OptionalProjectFileName = conffii.ICASA_Import.OptionalProjectFileName;
                        ImportCropLibrary = conffii.ICASA_Import.CropLibrary;
                        ImportModel ??= conffii.ICASA_Import.Model;
                        ImportParameterSet = conffii.ICASA_Import.ParameterSet;
                        ImportReferenceVariety = conffii.ICASA_Import.ReferenceVariety;
                        ReplaceProject |= conffii.ICASA_Import.ReplaceProject;

                        var unused = conffii.ICASA_Import.NoLongerRead();
                        if (unused.Count > 0)
                            Console.WriteLine("The import names the project's files itself; not read in the configuration: " + string.Join(", ", unused) + ".");
                    }
                    catch (Exception e)
                    {
                        throw new Exception("You have to provide All necessary inputs to do a translation");
                    }

                }


                if (!ByPassSimulation)
                {
                    if (isConfigAlone)
                    {

                        OutputDailyFiles = conffii.SimuItems.SaveDailyOutput;
                        ShowProgressSimu = conffii.SimuItems.ShowProgressSimu;
                        ProjectFilePath = conffii.SimuItems.ProjectPathAndFile;
                        OutputPath = conffii.SimuItems.OutputPath;
                        isSensAnalysis = conffii.General_Config_Items.isSensAnalysis;
                        iToRun = conffii.SimuItems.iToRun;
                    }
                    else isSensAnalysis = getConfForSensAnalysis;

                    DisplayRuns = conffii.SimuItems.RunsToDisplay;
                    SkipRuns = conffii.SimuItems.RunsToSkip;

                    OutputSelectedDates = conffii.SimuItems.OutputSelectedDates;

                    if (!isSensAnalysis)
                    {
                        try
                        {
                            SkipOverrideForRuns = conffii.SimuItems.ParOverride.SkipOverrideForRuns;
                            VarietalPars = conffii.ConvertToDict(conffii.SimuItems.ParOverride.ListVarietalPars);
                            NonVarietalPars = conffii.ConvertToDict(conffii.SimuItems.ParOverride.ListNonVarietalPars);
                            SoilParVals = conffii.ConvertToDict(conffii.SimuItems.ParOverride.ListSoilParVals);
                            SoilLayers = conffii.ConvertToDict(conffii.SimuItems.ParOverride.ListSoilLayersVal);
                            SiteParVals = conffii.ConvertToDict(conffii.SimuItems.ParOverride.ListSitesParVals);
                            ManParVals = conffii.ConvertToDict(conffii.SimuItems.ParOverride.ListManParVals);
                            ManByDate = conffii.ConvertToDict(conffii.SimuItems.ParOverride.ListManByDate);
                            ManByGS = conffii.ConvertToDict(conffii.SimuItems.ParOverride.ListManByGrowthStage);
                        }
                        catch (Exception e)
                        {
                            throw new Exception("For simulation without override add empty <ParOverride> element");
                        }


                    }
                    else
                    {

                        try
                        {
                            sensMode = conffii.SimuItems.SensitivityAnalysis.sensAnalysisMode;
                            if (sensMode != "Vector") SensAnlysis = conffii.ConvertToDict(conffii.SimuItems.SensitivityAnalysis.ListSensAnalysis);
                            else SensAnlysis = conffii.ConvertToDict(conffii.SimuItems.SensitivityAnalysis.ListSensAnalysisVector);
                        }
                        catch (Exception e)
                        {
                            throw new Exception("You have to provide All necessary inputs to do a sensitivity analysis");
                        }


                    }
                }
            }






        }


        private static Dictionary<string, Dictionary<int,Dictionary<string, double>>> MergeDictSoliL(List<Dictionary<string, Dictionary<int, Dictionary<string, double>>>> listDict)
        {
            Dictionary<string, Dictionary<int, Dictionary<string, double>>> result = new Dictionary<string, Dictionary<int, Dictionary<string, double>>>();

            foreach (Dictionary<string, Dictionary<int, Dictionary<string, double>>> dict in listDict)
            {
                foreach (string k in dict.Keys)
                {
                    Dictionary < int, Dictionary<string, double>> toAdd = dict[k];

                    if (!result.ContainsKey(k)) { result.Add(k, toAdd); }
                    else
                    {
                        foreach (int pn in toAdd.Keys) { try { result[k].Add(pn, toAdd[pn]); } catch { throw new Exception("You try to override twice the same parameter"); } };
                    }
                }
            }

            return result;
        }

        private static Dictionary<string, Dictionary<string, double>> MergeDictDouble(List<Dictionary<string, Dictionary<string, double>>> listDict)
        {
            Dictionary<string, Dictionary<string, double>> result = new Dictionary<string, Dictionary<string, double>>();

            foreach (Dictionary<string, Dictionary<string, double>> dict in listDict)
            {
                foreach (string k in dict.Keys)
                {
                    Dictionary<string, double> toAdd = dict[k];

                    if (!result.ContainsKey(k)) { result.Add(k, toAdd); }
                    else
                    {
                        foreach (string pn in toAdd.Keys) { try { result[k].Add(pn, toAdd[pn]); } catch { throw new Exception("You try to override twice the same parameter"); } };
                    }
                }
            }

            return result;
        }

        private static Dictionary<string, Dictionary<string, dynamic>> MergeDictDyn(List<Dictionary<string, Dictionary<string, dynamic>>> listDict)
        {
            Dictionary<string, Dictionary<string, dynamic>> result = new Dictionary<string, Dictionary<string, dynamic>>();

            foreach (Dictionary<string, Dictionary<string, dynamic>> dict in listDict)
            {
                foreach (string k in dict.Keys)
                {
                    Dictionary<string, dynamic> toAdd = dict[k];

                    if (!result.ContainsKey(k)) { result.Add(k, toAdd); }
                    else
                    {
                        foreach (string pn in toAdd.Keys) { try { result[k].Add(pn, toAdd[pn]); } catch { throw new Exception("You try to override twice the same parameter"); } };
                    }
                }
            }

            return result;
        }

        private static Dictionary<string, Dictionary<string, dynamic[]>> MergeDictManByGS(List<Dictionary<string, Dictionary<string, dynamic[]>>> listDict)
        {
            Dictionary<string, Dictionary<string, dynamic[]>> result = new Dictionary<string, Dictionary<string, dynamic[]>>();

            foreach (Dictionary<string, Dictionary<string, dynamic[]>> dict in listDict)
            {
                foreach (string k in dict.Keys)
                {
                    Dictionary<string, dynamic[]> toAdd = dict[k];

                    if (!result.ContainsKey(k)) { result.Add(k, toAdd); }
                    else
                    {
                        foreach (string pn in toAdd.Keys) { try { result[k].Add(pn, toAdd[pn]); } catch { throw new Exception("You try to override twice the same parameter"); } };
                    }
                }
            }

            return result;
        }

        private static Dictionary<string, Dictionary<string, double>> FillDicCrop(int j, int k, string[] args)
        {
            string run = "";
            Dictionary<string, Dictionary<string, double>> result = new Dictionary<string, Dictionary<string, double>>();
            while (!args[j].Contains("--") && j <= args.Length - 2)
            {
                if (args[j].Contains("["))
                {
                    k = j + 1;
                    run = args[j].Substring(1, args[j].Length - 2);
                    result.Add(run, new Dictionary<string, double>());

                    while (!args[k].Contains("[") && k + 1 <= args.Length - 1)
                    {
                        try { result[run].Add(args[k], double.Parse(args[k + 1])); k++; }
                        catch (FormatException e) { k++; }

                    }
                }
                j++;

            }

            return result;
        }


        private static Dictionary<string, Dictionary<string, dynamic>> FillDicDyn(int j, int k, string[] args)
        {
            string run = "";
            Dictionary<string, Dictionary<string, dynamic>> result = new Dictionary<string, Dictionary<string, dynamic>>();
            while (!args[j].Contains("--") && j <= args.Length - 2)
            {
                if (args[j].Contains("["))
                {
                    k = j + 1;
                    run = args[j].Substring(1, args[j].Length - 2);
                    result.Add(run, new Dictionary<string, dynamic>());
                    string skip = "";
                    while (!args[k].Contains("[") && k + 1 <= args.Length - 1)
                    {
                        try
                        {
                            result[run].Add(args[k], (double)double.Parse(args[k + 1]));
                        }
                        catch (FormatException e0)
                        {
                            try
                            {
                                result[run].Add(args[k], (bool)bool.Parse(args[k + 1]));
                            }
                            catch (FormatException e1)
                            {
                                try
                                {
                                    result[run].Add(args[k], (DateTime)DateTime.Parse(args[k + 1]));
                                }
                                catch (FormatException e2)
                                {
                                    if (args[k] != skip) result[run].Add(args[k], (string)args[k + 1]);
                                }

                            }
                        }

                        skip = args[k + 1];
                        k++;

                    }

                }
                j++;
            }
            return result;
        }

        private static Dictionary<string,Dictionary<int, Dictionary<string, double>>> FillDicSoilL(int j, int k, string[] args)
        {
            Dictionary<string, Dictionary<int, Dictionary<string, double>>> res = new Dictionary<string, Dictionary<int, Dictionary<string, double>>>();
            string run = "";

            while (!args[j].Contains("--") && j< args.Length-1)
            {
                if (args[j].Contains("["))
                {
                    k = j + 1;
                    run = args[j].Substring(1, args[j].Length - 2);
                    res.Add(run, new Dictionary<int, Dictionary<string, double>>());
                    while (!args[k].Contains("--") && !args[k].Contains("[") && k < args.Length-1)
                    {
                        int l = 0;
                        if (args[k].Contains("{"))
                        {
                            l= int.Parse(args[k].Substring(1, args[k].Length - 2));
                            res[run].Add(l, new  Dictionary<string, double>());
                            int m = k + 1;
                            while (!args[m].Contains("--") && !args[m].Contains("[") && !args[m].Contains("{"))
                            {
                                string par = args[m];
                                res[run][l].Add(par, 0.0);
                                double val= Double.Parse(args[m+1]);
                                res[run][l][par] =val;

                                m=m+2;
                                if (m >= args.Length - 1) break;
                            }
                        }
                        k++;
                    }
                }
                j++;
            }

            return res;

        }

        private static Dictionary<string, Dictionary<string, dynamic[]>> FillDicManGS(int j, int k, string[] args)
        {
            string run = "";
            k = j;
            Dictionary<string, Dictionary<string, dynamic[]>> result = new Dictionary<string, Dictionary<string, dynamic[]>>();
            while (!args[j].Contains("--") && j <= args.Length - 2)
            {


                //if (args[j].Contains("["))
                //{



                run = args[k].Substring(1, args[k].Length - 2);
                result.Add(run, new Dictionary<string, dynamic[]>());

                bool stop = false;
                int iGS = k + 1;
                int istop = iGS;
                while (!stop)
                {
                    

                    dynamic[] tabVal = new dynamic[3];
                    if (args[iGS].Contains("{") && !args[iGS].Contains("--"))
                    {
                        int itab = 0;

                        string GS = args[iGS].Substring(1, args[iGS].Length - 2);



                        while (!args[iGS+1].Contains("{") && !args[iGS+1].Contains("[") && !args[iGS+1].Contains("--"))
                        {
                            iGS++;
                            try
                            {
                                itab++;
                                tabVal[itab] = (double)double.Parse(args[iGS]);
                            }
                            catch (FormatException e0)
                            {
                                itab = 0;
                                tabVal[itab] = (string)args[iGS];

                            }

                            try { args[iGS + 1].Contains("{"); }
                            catch (Exception e1) { break; }
                        }
                        result[run].Add(GS, tabVal);
                        iGS++;
                    }

                    try { args[iGS].Contains("{"); }
                    catch (Exception e1) { break; }
                    if (args[iGS+1].Contains("[") || args[iGS+1].Contains("--") || istop> args.Length) stop = true;
                    istop++;
                }
                //}
                //}
                j++;
                k = k + 1;
                while (!args[k].Contains("[")) { k++; try { args[k].Contains("["); }
                    catch (Exception e1) { break; }
                    
                }
                if (args[k-1].Contains("--")) { break; }
                try { args[k].Contains("["); }
                catch (Exception e1) { break; }
            }

            return result;
        }




        private static Dictionary<string, dynamic[]> FillSensVector(int i, string[] args)
        {
            string par = "";
            Dictionary<string, dynamic[]> result = new Dictionary<string, dynamic[]>();

            while (i < args.Length)
            {
                if (args[i] == "+Dates") while (args[i] != "Dates+") { i++; continue; }
                if (args[i] == "Dates+") i++;

                    try { double.Parse(args[i]); }
                catch
                {
                    int k = i + 1;
                    int count = 0;
                    par = args[i];
                    bool isInt = true;

                    while (isInt)
                    {
                        count++;
                        if (k < args.Length)
                        {
                            try
                            {
                                double.Parse(args[k]);

                                isInt = true;

                            }
                            catch (FormatException e0) { isInt = false; }
                        }
                        else isInt = false;
                        k++;
                    }

                    k = i + 1;
                    dynamic[] tab = new dynamic[count-1];
                    isInt = true;

                    while (isInt)
                    {
                        if (k < args.Length)
                        {
                            try
                            {
                                tab[k-i-1] = (double)double.Parse(args[k]);

                                isInt = true;

                            }
                            catch (FormatException e0) { isInt = false; }
                        }
                        else isInt = false;
                        k++;

                    }
                    result.Add(par, tab);
                    i += count;
                }

            }
                    return result;
        }

        private static Dictionary<string, dynamic[]> FillSens(int i,string[] args)
        {
            string par = "";
            Dictionary<string, dynamic[]> result = new Dictionary<string, dynamic[]>();
            int count = 0;

            while (i < args.Length)
            {

                if (args[i] == "+Dates") while (args[i] != "Dates+") { i++; continue; }
                if (args[i] == "Dates+") i++;

                    if (!args[i].Contains("["))
                {

                    try { double.Parse(args[i]); }
                    catch
                    {
                        int k = i + 1;
                        bool isInt = true;

                        while (isInt)
                        {
                            count++;
                            if (k < args.Length)
                            {
                                if (args[k].Contains("[")) isInt = true;
                                else
                                {
                                    try
                                    {
                                        double.Parse(args[k]);

                                        isInt = true;

                                    }
                                    catch (FormatException e0) { isInt = false; }
                                }
                            }
                            else isInt = false;
                            k++;
                        }
                    }
                }

                if (!args[i].Contains("["))
                {

                    try { double.Parse(args[i]); }
                    catch
                    {
                        int k = i + 1;
                        par = args[i];
                        bool isInt = true;

                        dynamic[] tab = new dynamic[count - 1];
                        isInt = true;

                        while (isInt)
                        {
                            if (k < args.Length)
                            {
                                if (args[k].Contains("["))
                                {
                                    tab[k - i - 1] = (string)args[k].Substring(1, args[k].Length - 2);

                                    isInt = true;
                                }
                                else
                                {
                                    try
                                    {
                                        if(k - i - 1==1) tab[k - i - 1] = (int)int.Parse(args[k]);
                                        else tab[k - i - 1] = (double)double.Parse(args[k]);

                                        isInt = true;

                                    }
                                    catch (FormatException e0) { isInt = false; }
                                }

                            }
                            else isInt = false;
                            k++;

                        }
                        result.Add(par, tab);
                        i += count;
                        count = 0;
                    }
                }
            }

            return result;
        }

            private static void LoadProjectFile()
        {
            try
            {
                ProjectFile.Load(ProjectFilePath, false);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException("Couldn't load the project file.", e);
            }
        }

        //private static void RunProjectFile(string varietyToOverride = null, string parameterName = null, double parameterValue =0)
        private static void RunProjectFile(List<string> SkipOverrideForRuns,
                                           Dictionary<string, Dictionary<string, double>> VarietalPars,
                                           Dictionary<string, Dictionary<string, double>> NonVarietalPars,
                                           //Dictionary<string, Dictionary<string, double>> GlobNonVarietalPars,
                                           Dictionary<string, Dictionary<string, dynamic>> SoilParVals,
                                           Dictionary<string, Dictionary<int, Dictionary<string, double>>> SoilLayers,
                                           Dictionary<string, Dictionary<string, dynamic>> SiteParVals,
                                           Dictionary<string, Dictionary<string, dynamic>> ManParVals,
                                           Dictionary<string, Dictionary<DateTime, dynamic[]>> ManByDate,
                                           Dictionary<string, Dictionary<string, dynamic[]>> ManByGS, List<DateTime> OutputSelectedDates)
        {
            // the validation before the run, as the application makes it: an error stops here, before any step
            if (!Mosaic.Checks.RunValidation.CheckProject(Console.Out))
                throw new InvalidOperationException("The validation before the run found errors: nothing was run.");

            ProjectHelper.ForEachMultiRun("Running " + ProjectFilePath, true, null, OutputPath, DisplayRuns, SkipRuns, null, ShowProgressSimu,
                                          VarietalPars, NonVarietalPars, SoilParVals, SoilLayers, SiteParVals,ManParVals,
                                          ManByDate, ManByGS, OutputSelectedDates, iToRun,0);

        }
        private static void RunSensivityAnalysis(List<string> SkipOverrideForRuns, Dictionary<string, Dictionary<string, dynamic[]>> SensAnlysis,List<DateTime> OutputSelectedDates)
        {


            ProjectHelper.ForEachSensRun("Running " + ProjectFilePath, true, null, OutputPath, DisplayRuns, SkipRuns, ShowProgressSimu, null,
                                           SensAnlysis, OutputSelectedDates);
        }

        internal static ConfigFileItem Deserialize(string file)
        {

            XmlSerializer x = new XmlSerializer(typeof(ConfigFileItem));
            StreamReader reader = new StreamReader(file);
            return (ConfigFileItem)x.Deserialize(reader);


        }


    }
}
