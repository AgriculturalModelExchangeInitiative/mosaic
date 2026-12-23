using System;
using Mosaic.Kiosk;
using Mosaic.Project;
using K = Mosaic.Kiosk.SimulationVariables;

namespace Mosaic.Simulation
{
    /// <summary>
    /// Whether to sow today. Six criteria, evaluated once a day, at the end of the day.
    ///
    /// <para><b>This is a pass, not configuration.</b> It reads — the weather over the days AHEAD, and
    /// the soil water as this day left it — and it writes: a sowing date, and five thresholds it
    /// relaxes a little further every day that passes. It has the shape of a component and it belongs
    /// in the day; it sits outside the orchestrator because it needs the weather FILE rather than the
    /// day's weather, and the blackboard carries the day.</para>
    ///
    /// <para><b>NO TEST EXERCISES ANY OF THIS.</b> The reference project sets
    /// <c>IsSowDateEstimate</c> false in all 356 of its management entries, so <see cref="Evaluate"/>
    /// is never called across the sixteen treatments and 2 156 simulated days — and
    /// <see cref="SowingWindow.Resolve"/> only ever takes its fixed-date branch. That is why lifting
    /// this out of <c>Run</c> came through bit-identical at the first attempt: it does not run. Anyone
    /// restructuring it should know that the non-regression cannot confirm the work, and will not
    /// report breaking it either.</para>
    ///
    /// <para><b>The forward look is the reason.</b> <c>MeanTemp</c>, <c>MinTemp</c> and <c>Rain</c> are
    /// asked for <c>CurrentDate + 1 .. + CheckDays</c>: the decision is made on a forecast the file
    /// happens to contain. No kiosk variable can express that, because the blackboard holds one day.
    /// </para>
    ///
    /// <para><b>Relaxation is a ratchet.</b> Once <c>DoRelax</c> starts moving a threshold, the moved
    /// value is what the next day relaxes further — the thresholds are state, not parameters. That is
    /// why they live here and are not re-read from the management each day.</para>
    ///
    /// <para><b>One counter behaves unlike the others.</b> <c>numdSoilMois</c> is not reset at the top
    /// of the evaluation: it is zeroed or incremented by the moisture test itself, so it counts
    /// CONSECUTIVE wet days and survives across days. The other four are per-day tallies. Preserved as
    /// found.</para>
    /// </summary>
    public sealed class SowingDecision
    {
        private readonly Weather _weather;
        private readonly bool _doRelax;
        private readonly double _skipDays;
        private readonly double _checkDaysTemp, _checkDaysPcp;
        private readonly DateTime _maxSowDate;

        /// <summary>
        /// The field-capacity water per layer: the soil's description, not a value of the day — handed in, as the board no
        /// longer carries the soil profile.
        /// </summary>
        private readonly double[] _fieldCapacity;

        /// <summary>The soil layer the moisture and workability tests look at.</summary>
        private readonly int _checkLay;

        // the thresholds, as the management gave them: the relaxation curves are anchored here
        private readonly double _origTAveThr, _origTMinThr, _origSoilMoistThr;
        private readonly double _origCumPcpThr, _origSoilWorkabThr;

        // the floor (or ceiling, for workability) each threshold relaxes towards
        private const double TAveThrRelax = 0;
        private const double TMinThrRelax = -4;
        private const double SoilMoistThrRelax = 0;
        private const double CumPcpThrRelax = 3;
        private const double SoilWorkabThrRelax = 1.5;

        // the exponents, set once from the width of the sowing window
        private readonly double _poTAveThr, _poTMinThr, _poSoilMoistThr;
        private readonly double _poCumPcpThr, _poSoilWorkabThr;

        // the thresholds as they now stand -- state, relaxed day after day
        private double _tAveThr, _tMinThr, _soilMoistThr, _cumPcpThr, _soilWorkabThr;

        // tallies. numdSoilMois is the odd one out; see the class remarks.
        private int _numdSkipDays, _numdFreezing, _numdSoilTemp, _numdSoilMois;
        private double _numdPcp;

        // the six criteria. TRUE means "this one is not satisfied yet", so any of them keeps the
        // search going -- which is why they are OR-ed below.
        private bool _flagSkipDays = true;
        private bool _flagFreezing = true;
        private bool _flagSoilMois = true;
        private bool _flagSoilTemp = true;
        private bool _flagCumPcp = true;
        private bool _flagWorkabil = true;
        private bool _flagMaxDate = true;

        /// <summary>
        /// Whether the search must go on. False on the day every criterion is met — or on the day the
        /// sowing window runs out, which ends the search just as firmly and for the opposite reason.
        /// </summary>
        public bool MustKeepLooking { get; set; } = true;

        public SowingDecision(
            Weather weather, ManagementItem management,
            DictionaryKiosk kiosk, DateTime windowOpens, DateTime maxSowDate, double[] fieldCapacity)
        {
            _weather = weather;
            _fieldCapacity = fieldCapacity;
            _doRelax = management.DoRelax;
            _skipDays = Math.Max(1, management.SkipDays);
            _checkDaysTemp = management.CheckDaysTemp;
            _checkDaysPcp = management.CheckDaysPcp;
            _maxSowDate = maxSowDate;

            // To enable using soil depth without any limitations
            _checkLay = Convert.ToInt16(Math.Ceiling(management.CheckDepth / 5)); // Soil layer to be ckecked
            _checkLay = Math.Min(_checkLay, Layers(kiosk, K.Soil.AvailableWater)) - 1;

            _tAveThr = _origTAveThr = management.TAveThr;
            _tMinThr = _origTMinThr = management.TMinThr;
            _soilMoistThr = _origSoilMoistThr = management.SoilMoistThr;
            _cumPcpThr = _origCumPcpThr = management.CumPcpThr;
            _soilWorkabThr = _origSoilWorkabThr = management.SoilWorkabThr;

            // The width of the window sets how fast each threshold gives way: a wide window relaxes
            // slowly, a narrow one has no time to. Read AFTER the window has been resolved.
            double length = (int)(maxSowDate - windowOpens).TotalDays;

            _poTAveThr = DecreasePower(_tAveThr, TAveThrRelax, length);
            _poTMinThr = DecreasePower(_tMinThr, TMinThrRelax, length);
            _poSoilMoistThr = DecreasePower(_soilMoistThr, SoilMoistThrRelax, length);
            _poCumPcpThr = DecreasePower(_cumPcpThr, CumPcpThrRelax, length);
            _poSoilWorkabThr = IncreasePower(_soilWorkabThr, SoilWorkabThrRelax, length);
        }

        /// <summary>
        /// Today's verdict. Sets <see cref="MustKeepLooking"/>; the caller acts on it.
        /// </summary>
        public void Evaluate(DictionaryKiosk kiosk)
        {
            // READ HERE, not handed in. These five were properties on SimulationRun that existed for
            // this method and almost nothing else -- the run held them because this needed somewhere to
            // ask. A reader that names what it reads, where it reads it, is the same rule the day's
            // steps follow.
            var today = Read<DateTime>(kiosk, K.Time.CurrentDate);
            var available = Layer(kiosk, K.Soil.AvailableWater);
            var excess = Layer(kiosk, K.Soil.ExcessWater);
            var maxAvailable = Layer(kiosk, K.Soil.MaxAvailableWater);
            var fieldCapacity = _fieldCapacity != null && _checkLay >= 0 && _checkLay < _fieldCapacity.Length ? _fieldCapacity[_checkLay] : 0;

            // Checking sowing conditions:
            // Skip days
            _numdSkipDays += 1;
            _flagSkipDays = (_numdSkipDays <= _skipDays);

            _flagMaxDate = true;
            _flagSoilMois = true;
            _flagCumPcp = true;
            _flagSoilTemp = true;
            _flagFreezing = true;
            _flagWorkabil = true;

            if (!_flagSkipDays)
            {
                if (_doRelax)
                {
                    // The criteria are relaxed here using four exponential curves, if DoRelax=TRUE
                    var n = _numdSkipDays - _skipDays - 1;
                    _tAveThr = ExpoDecrease(_tAveThr, TAveThrRelax, _origTAveThr, n, _poTAveThr);
                    _tMinThr = ExpoDecrease(_tMinThr, TMinThrRelax, _origTMinThr, n, _poTMinThr);
                    _soilMoistThr = ExpoDecrease(_soilMoistThr, SoilMoistThrRelax, _origSoilMoistThr, n, _poSoilMoistThr);
                    _cumPcpThr = ExpoDecrease(_cumPcpThr, CumPcpThrRelax, _origCumPcpThr, n, _poCumPcpThr);
                    _soilWorkabThr = ExpoIncrease(_soilWorkabThr, SoilWorkabThrRelax, _origSoilWorkabThr, n, _poSoilWorkabThr);
                }

                // Average daily air temperature
                _numdSoilTemp = 0;
                for (var i = 1; i <= _checkDaysTemp; ++i)
                {
                    if (_weather.MeanTemp(today.AddDays(i)) >= _tAveThr)
                    {
                        _numdSoilTemp += 1;
                    }
                }
                _flagSoilTemp = (_numdSoilTemp < _checkDaysTemp);


                // Minimum daily air temperature (frost risk)
                _numdFreezing = 0;
                for (var i = 1; i <= _checkDaysTemp; ++i)
                {
                    if (_weather.MinTemp(today.AddDays(i)) >= _tMinThr)
                    {
                        _numdFreezing += 1;
                    }
                }
                _flagFreezing = (_numdFreezing < _checkDaysTemp);


                // Cumulative precipitation
                _numdPcp = 0;
                for (var i = 1; i <= _checkDaysPcp; ++i)
                {
                    _numdPcp += _weather.Rain(today.AddDays(i)) / Run.MMwaterToGwater;
                }
                _flagCumPcp = (_numdPcp < _cumPcpThr);


                // Soil moisture
                if (available < _soilMoistThr * maxAvailable)
                    _numdSoilMois = 0;
                if (available >= _soilMoistThr * maxAvailable)
                    _numdSoilMois += 1;
                _flagSoilMois = (_numdSoilMois == 0);


                // Soil compaction (workability)
                _flagWorkabil = ((available +
                    excess) / fieldCapacity
                    > _soilWorkabThr);
            }

            _flagMaxDate = (today < _maxSowDate.AddDays(-1));
            MustKeepLooking = _flagMaxDate & (_flagSkipDays || _flagSoilMois || _flagCumPcp
                || _flagSoilTemp || _flagFreezing || _flagWorkabil);
        }

        // ---------------------------------------------------------------- reading the blackboard

        /// <summary>The checked layer's value, or zero if the profile does not reach that deep.</summary>
        private double Layer(DictionaryKiosk kiosk, VariableInfo variable)
        {
            var values = Read<double[]>(kiosk, variable);
            return values != null && _checkLay >= 0 && _checkLay < values.Length ? values[_checkLay] : 0;
        }

        private static int Layers(DictionaryKiosk kiosk, VariableInfo variable) =>
            Read<double[]>(kiosk, variable)?.Length ?? 0;

        private static T Read<T>(DictionaryKiosk kiosk, VariableInfo variable) =>
            kiosk.TryGet<T>(variable, out var value) ? value : default;

        private static double DecreasePower(double value, double threshold, double length)
        {
            if (value > threshold) return Math.Log(value - threshold + 1) / length;
            else return 1;
        }
        private static double IncreasePower(double value, double threshold, double length)
        {
            if (value < threshold) return Math.Log(threshold - value + 1) / length;
            else return 1;
        }
        private static double ExpoDecrease(double value, double threshold, double baseval, double n, double power)
        {
            if (value > threshold) return baseval + 1 - Math.Exp(n * power);
            else return value;
        }
        private static double ExpoIncrease(double value, double threshold, double baseval, double n, double power)
        {
            if (value < threshold) return baseval - 1 + Math.Exp(n * power);
            else return value;
        }
    }
}
