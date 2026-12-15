/*
 Copyright (c) 2023-2024. Sylvain Guillet (sylvain.guillet@tutamail.com)
 */

#include<gtest/gtest.h>
#include "TestParameters.h"
#include "Proxy.h"
#include "InertialFrames.h"
#include "Spacecraft.h"
#include <Converters.cpp>
#include <TLE.h>
#include <Constants.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <functional>
#include <iostream>
#include <locale>
#include <sstream>
#include <string>
#include <vector>

namespace
{
    // The number of windows a search proxy wrote, for the tests that read the windows themselves (#653)
    int windowCount{};

    // The epochs start + i·step of a window, i from 0 while within it, as SpiceAPI gives them to the read proxies (#563)
    std::vector<double> WindowEpochs(const IO::Astrodynamics::API::DTO::WindowDTO &window, double step)
    {
        std::vector<double> epochs;
        for (int i = 0; window.start + i * step <= window.end; ++i)
        {
            epochs.push_back(window.start + i * step);
        }
        return epochs;
    }

    bool ReadEphemerisOverWindow(const IO::Astrodynamics::API::DTO::WindowDTO &window, int observerId, int targetId, const char *frame,
                                 const char *aberration, double step, IO::Astrodynamics::API::DTO::StateVectorDTO *stateVectors)
    {
        const auto epochs = WindowEpochs(window, step);
        return ReadEphemerisProxy(epochs.data(), static_cast<int>(epochs.size()), observerId, targetId, frame, aberration, stateVectors);
    }

    bool ReadOrientationOverWindow(const IO::Astrodynamics::API::DTO::WindowDTO &window, int spacecraftId, double tolerance, const char *frame,
                                   double step, IO::Astrodynamics::API::DTO::StateOrientationDTO *so)
    {
        const auto epochs = WindowEpochs(window, step);
        return ReadOrientationProxy(epochs.data(), static_cast<int>(epochs.size()), spacecraftId, tolerance, frame, so);
    }
}

TEST(API, FindWindowsOnCoordinateConstraintProxy)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = 730036800.0;
    searchWindow.end = 730123200;
    ASSERT_TRUE(FindWindowsOnCoordinateConstraintProxy(searchWindow, 399013, 301, "DSS-13_TOPO", "LATITUDINAL", "LATITUDE", ">",
                                           0.0, 0.0, "NONE", 60.0,
                                           windows, 1000, &windowCount));

    ASSERT_STREQ("2023-02-19 14:33:08.917987 (TDB)", ToTDBWindow(windows[0]).GetStartDate().ToString().c_str());
    ASSERT_STREQ("2023-02-19 23:58:50.814787 (UTC)", ToTDBWindow(windows[0]).GetEndDate().ToUTC().ToString().c_str());
}

TEST(API, FindWindowsOnDistanceConstraintProxy)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = IO::Astrodynamics::Time::TDB("2007 JAN 1").GetSecondsFromJ2000().count();
    searchWindow.end = IO::Astrodynamics::Time::TDB("2007 APR 1").GetSecondsFromJ2000().count();
    ASSERT_TRUE(FindWindowsOnDistanceConstraintProxy(searchWindow, 399, 301, ">", 400000000, "NONE", 86400.0, windows, 1000, &windowCount));

    ASSERT_STREQ("2007-01-08 00:11:07.628591 (TDB)", ToTDBWindow(windows[0]).GetStartDate().ToString().c_str());
    ASSERT_STREQ("2007-01-13 06:37:47.948144 (TDB)", ToTDBWindow(windows[0]).GetEndDate().ToString().c_str());
    ASSERT_STREQ("2007-03-29 22:53:58.151896 (TDB)", ToTDBWindow(windows[3]).GetStartDate().ToString().c_str());
    ASSERT_STREQ("2007-04-01 00:01:05.185654 (TDB)", ToTDBWindow(windows[3]).GetEndDate().ToString().c_str());
}

TEST(API, FindWindowsOnIlluminationConstraintProxy)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = IO::Astrodynamics::Time::TDB("2021-05-17 12:00:00 TDB").GetSecondsFromJ2000().count();
    searchWindow.end = IO::Astrodynamics::Time::TDB("2021-05-18 12:00:00 TDB").GetSecondsFromJ2000().count();
    IO::Astrodynamics::API::DTO::PlanetodeticDTO geodetic(2.2 * IO::Astrodynamics::Constants::DEG_RAD,
                                                          48.0 * IO::Astrodynamics::Constants::DEG_RAD, 0.0);
    ASSERT_TRUE(FindWindowsOnIlluminationConstraintProxy(searchWindow, 10, "SUN", 399, "IAU_EARTH",
                                             geodetic, "INCIDENCE", "<",
                                             IO::Astrodynamics::Constants::PI2 -
                                             IO::Astrodynamics::Constants::OfficialTwilight, 0.0,
                                             "CN+S", 4.5 * 60 * 60, "Ellipsoid", windows, 1000, &windowCount));

    ASSERT_STREQ("2021-05-17 12:00:00.000000 (TDB)", ToTDBWindow(windows[0]).GetStartDate().ToString().c_str());
    ASSERT_STREQ("2021-05-17 19:34:33.699813 (UTC)", ToTDBWindow(windows[0]).GetEndDate().ToUTC().ToString().c_str());
    ASSERT_STREQ("2021-05-18 04:17:40.875540 (UTC)", ToTDBWindow(windows[1]).GetStartDate().ToUTC().ToString().c_str());
    ASSERT_STREQ("2021-05-18 12:00:00.000000 (TDB)", ToTDBWindow(windows[1]).GetEndDate().ToString().c_str());
}

TEST(API, FindWindowsOnOccultationConstraintProxy)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = IO::Astrodynamics::Time::TDB("2001 DEC 13").GetSecondsFromJ2000().count();
    searchWindow.end = IO::Astrodynamics::Time::TDB("2001 DEC 15").GetSecondsFromJ2000().count();
    ASSERT_TRUE(FindWindowsOnOccultationConstraintProxy(searchWindow, 399, 10, "IAU_SUN", "ELLIPSOID", 301, "IAU_MOON", "ELLIPSOID",
                                            "ANY", "LT", 3600.0, windows, 1000, &windowCount));

    ASSERT_STREQ("2001-12-14 20:10:15.410588 (TDB)", ToTDBWindow(windows[0]).GetStartDate().ToString().c_str());
    ASSERT_STREQ("2001-12-14 21:35:49.100520 (TDB)", ToTDBWindow(windows[0]).GetEndDate().ToString().c_str());
}

// #496: the native search passed "ELLIPSOID" as the shape of every front body to gfoclt_c, so that a point front body
// (its frame blank) made SPICE fail. The Moon's center across the Sun's disc from DSS-65 on 2005-10-03, against gfoclt_c
// with a POINT front body converged to 1e-9 s (tools/occultation_reference, "dss65_2005_point_front ANY NONE POINT":
// 181599513.5947857 to 181604529.2431715 TDB seconds, on the kernels of the .NET tests). The C++ tests load another
// earth_latest_high_prec.bpc, which moves DSS-65 and the edges by up to 6.26e-7 s on Linux x64, Windows x64 and macOS
// arm64 alike (CI run 44225490669): within 1.3e-6 s, twice that. Where the test calls CSPICE (not on Windows,
// whose DLL does not export it), the proxy is gfoclt_c on the same kernels, step and window, bit for bit
TEST(API, FindWindowsOnOccultationConstraintProxyOfAPointFrontBody)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = IO::Astrodynamics::Time::TDB("2005-10-03 00:00:00 TDB").GetSecondsFromJ2000().count();
    searchWindow.end = IO::Astrodynamics::Time::TDB("2005-10-04 00:00:00 TDB").GetSecondsFromJ2000().count();
    for (auto &window: windows)
    {
        window.start = window.end = std::nan("");
    }
    ASSERT_TRUE(FindWindowsOnOccultationConstraintProxy(searchWindow, 399065, 10, "IAU_SUN", "ELLIPSOID", 301, "", "POINT",
                                                        "ANY", "NONE", 360.0, windows, 1000, &windowCount)) << GetLastErrorProxy();
    std::cout << "MEASURE #496 point front body, proxy - gfoclt_c (1e-9 s, the .NET tests' kernels): " << std::scientific
              << windows[0].start - 181599513.5947857 << " s, " << windows[0].end - 181604529.2431715 << " s"
              << std::defaultfloat << std::endl;
    EXPECT_NEAR(181599513.5947857, windows[0].start, 1.3e-6);
    EXPECT_NEAR(181604529.2431715, windows[0].end, 1.3e-6);
    EXPECT_TRUE(std::isnan(windows[1].start));
#if !defined(_WIN32)
    SPICEDOUBLE_CELL(cnfine, 2);
    SPICEDOUBLE_CELL(result, 20);
    wninsd_c(searchWindow.start, searchWindow.end, &cnfine);
    gfoclt_c("ANY", "301", "POINT", " ", "10", "ELLIPSOID", "IAU_SUN", "NONE", "399065", 360.0, &cnfine, &result);
    ASSERT_FALSE(failed_c());
    ASSERT_EQ(1, wncard_c(&result));
    SpiceDouble start{}, end{};
    wnfetd_c(&result, 0, &start, &end);
    EXPECT_EQ(start, windows[0].start);
    EXPECT_EQ(end, windows[0].end);
#endif
    EXPECT_TRUE(std::isnan(windows[1].start));
}


// #653: each window proxy copied the first 1000 windows of its result and dropped the rest without an error, and the cell of
// gfilum_c held 1000 windows (SPICE(WINDOWEXCESS) for more). Every window of the native cell, 10000, is written to the
// caller's buffer, its number in count. The Moon's X in IAU_EARTH crosses 0 2126 times in the 1100 days from J2000, and the
// point (0, 0, 0) of the Earth is in the night 1100 times (gfposc_c and gfilum_c with a cell of 20000 windows, Linux x64,
// 2026-11-17); where the test calls CSPICE (not on Windows), the windows are those of gfposc_c bit for bit
TEST(API, FindWindowsProxiesWriteEveryWindowOfTheirCell)
{
    std::vector<IO::Astrodynamics::API::DTO::WindowDTO> windows(10000);
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = 0.0;
    searchWindow.end = 1100.0 * 86400.0;
    int count{-1};
    ASSERT_TRUE(FindWindowsOnCoordinateConstraintProxy(searchWindow, 399, 301, "IAU_EARTH", "RECTANGULAR", "X", "=", 0.0, 0.0, "NONE", 3600.0,
                                                       windows.data(), static_cast<int>(windows.size()), &count)) << GetLastErrorProxy();
    ASSERT_EQ(2126, count);
#if !defined(_WIN32)
    static SpiceDouble cnfineData[SPICE_CELL_CTRLSZ + 2];
    static SpiceDouble resultData[SPICE_CELL_CTRLSZ + 40000];
    SpiceCell cnfine{SPICE_DP, 0, 2, 0, SPICETRUE, SPICEFALSE, SPICEFALSE, cnfineData, &cnfineData[SPICE_CELL_CTRLSZ]};
    SpiceCell result{SPICE_DP, 0, 40000, 0, SPICETRUE, SPICEFALSE, SPICEFALSE, resultData, &resultData[SPICE_CELL_CTRLSZ]};
    wninsd_c(searchWindow.start, searchWindow.end, &cnfine);
    gfposc_c("301", "IAU_EARTH", "NONE", "399", "RECTANGULAR", "X", "=", 0.0, 0.0, 3600.0, 20000, &cnfine, &result);
    ASSERT_FALSE(failed_c());
    ASSERT_EQ(count, wncard_c(&result));
    for (int i = 0; i < count; ++i)
    {
        SpiceDouble start{}, end{};
        wnfetd_c(&result, i, &start, &end);
        ASSERT_EQ(start, windows[i].start);
        ASSERT_EQ(end, windows[i].end);
    }
#endif

    count = -1;
    IO::Astrodynamics::API::DTO::PlanetodeticDTO point(0.0, 0.0, 0.0);
    ASSERT_TRUE(FindWindowsOnIlluminationConstraintProxy(searchWindow, 301, "SUN", 399, "IAU_EARTH", point, "INCIDENCE", ">",
                                                         IO::Astrodynamics::Constants::PI2, 0.0, "NONE", 3600.0, "Ellipsoid",
                                                         windows.data(), static_cast<int>(windows.size()), &count)) << GetLastErrorProxy();
    ASSERT_EQ(1100, count);
}

// A buffer smaller than the windows found: false with the message, nothing written, the count left as it was (#653)
TEST(API, FindWindowsProxyOfASmallBufferWritesNothing)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    for (auto &window: windows)
    {
        window.start = window.end = -1.0;
    }
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = 0.0;
    searchWindow.end = 1100.0 * 86400.0;
    int count{-1};
    ASSERT_FALSE(FindWindowsOnCoordinateConstraintProxy(searchWindow, 399, 301, "IAU_EARTH", "RECTANGULAR", "X", "=", 0.0, 0.0, "NONE", 3600.0,
                                                        windows, 1000, &count));
    ASSERT_STREQ("The search found 2126 windows, more than the 1000 the buffer holds", GetLastErrorProxy());
    ASSERT_EQ(-1, count);
    for (const auto &window: windows)
    {
        ASSERT_EQ(-1.0, window.start);
    }
}

// A search SPICE cannot run returns false with SPICE's message, and writes no window (fourth round of #668: before, the
// proxies printed the error, dropped it and returned no window, which a caller could not tell from a condition that never
// holds)
namespace
{
    IO::Astrodynamics::API::DTO::WindowDTO SearchWindow(const char *start, const char *end)
    {
        IO::Astrodynamics::API::DTO::WindowDTO window{};
        window.start = IO::Astrodynamics::Time::TDB(start).GetSecondsFromJ2000().count();
        window.end = IO::Astrodynamics::Time::TDB(end).GetSecondsFromJ2000().count();
        return window;
    }

    // Windows pre-filled with a sentinel, which a failed search must leave as it is
    void FillWindows(IO::Astrodynamics::API::DTO::WindowDTO windows[1000])
    {
        for (int i = 0; i < 1000; ++i)
        {
            windows[i].start = -1.0;
            windows[i].end = -1.0;
        }
    }

    void AssertNoWindowWritten(const IO::Astrodynamics::API::DTO::WindowDTO windows[1000])
    {
        for (int i = 0; i < 1000; ++i)
        {
            ASSERT_EQ(-1.0, windows[i].start);
            ASSERT_EQ(-1.0, windows[i].end);
        }
    }
}

TEST(API, FindWindowsOnCoordinateConstraintProxyUnknownFrame)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    FillWindows(windows);
    ASSERT_FALSE(FindWindowsOnCoordinateConstraintProxy(SearchWindow("2024 MAR 1", "2024 MAR 10"), 399, 301, "NOT_A_FRAME_668",
                                                        "RECTANGULAR", "Z", ">", 0.0, 0.0, "NONE", 3600.0, windows, 1000, &windowCount));
    ASSERT_NE(nullptr, std::strstr(GetLastErrorProxy(), "NOT_A_FRAME_668"));
    ASSERT_NE(nullptr, std::strstr(GetLastErrorProxy(), "not recognized"));
    AssertNoWindowWritten(windows);
    // The error is reset: a valid search after it runs
    ASSERT_TRUE(FindWindowsOnCoordinateConstraintProxy(SearchWindow("2024 MAR 1", "2024 MAR 10"), 399, 301, "J2000",
                                                       "RECTANGULAR", "Z", "<", 0.0, 0.0, "NONE", 3600.0, windows, 1000, &windowCount));
}

TEST(API, FindWindowsOnDistanceConstraintProxyOutOfCoverage)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    FillWindows(windows);
    ASSERT_FALSE(FindWindowsOnDistanceConstraintProxy(SearchWindow("2160 MAR 1", "2160 MAR 10"), 399, 301, ">", 400000000.0,
                                                      "NONE", 3600.0, windows, 1000, &windowCount));
    ASSERT_NE(nullptr, std::strstr(GetLastErrorProxy(), "Insufficient ephemeris data"));
    AssertNoWindowWritten(windows);
}

// #727: ActivateErrorManagement set erract_c to RETURN only, so that SPICE also printed the banner of every error the
// proxies report through GetLastErrorProxy on the standard output; its error output is NONE (errprt_c, decided by
// S. Guillet, 2026-11-17). Failed calls of a window search, a read and a transformation: their messages, and nothing on the
// standard output (captured at its file descriptor, which SPICE's f2c output writes through)
TEST(API, FailedProxiesPrintNothingOnTheStandardOutput)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    FillWindows(windows);
    testing::internal::CaptureStdout();
    const bool searched = FindWindowsOnDistanceConstraintProxy(SearchWindow("2160 MAR 1", "2160 MAR 10"), 399, 301, ">", 400000000.0,
                                                               "NONE", 3600.0, windows, 1000, &windowCount);
    const std::string searchMessage = GetLastErrorProxy();
    const auto state = ReadEphemerisAtGivenEpochProxy(IO::Astrodynamics::Time::TDB("2160 MAR 1").GetSecondsFromJ2000().count(), 399, 301,
                                                      "J2000", "NONE");
    const std::string readMessage = GetLastErrorProxy();
    const auto rotation = TransformFrameProxy("NOT_A_FRAME_727", "J2000", 0.0);
    const std::string transformMessage = GetLastErrorProxy();
    std::fflush(nullptr);
    const std::string output = testing::internal::GetCapturedStdout();
    ASSERT_FALSE(searched);
    ASSERT_NE(std::string::npos, searchMessage.find("Insufficient ephemeris data"));
    ASSERT_TRUE(std::isnan(state.position.x));
    ASSERT_NE(std::string::npos, readMessage.find("Insufficient ephemeris data"));
    ASSERT_TRUE(std::isnan(rotation.Rotation.w));
    ASSERT_FALSE(transformMessage.empty());
    EXPECT_EQ(std::string(), output);
}

TEST(API, FindWindowsOnOccultationConstraintProxyOutOfCoverage)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    FillWindows(windows);
    ASSERT_FALSE(FindWindowsOnOccultationConstraintProxy(SearchWindow("2160 MAR 1", "2160 MAR 10"), 399, 10, "IAU_SUN", "ELLIPSOID",
                                                         301, "IAU_MOON", "ELLIPSOID", "ANY", "LT", 3600.0, windows, 1000, &windowCount));
    ASSERT_NE(nullptr, std::strstr(GetLastErrorProxy(), "2160"));
    AssertNoWindowWritten(windows);
}

TEST(API, FindWindowsOnIlluminationConstraintProxyUnknownFrame)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    FillWindows(windows);
    IO::Astrodynamics::API::DTO::PlanetodeticDTO geodetic(2.2 * IO::Astrodynamics::Constants::DEG_RAD,
                                                          48.0 * IO::Astrodynamics::Constants::DEG_RAD, 0.0);
    ASSERT_FALSE(FindWindowsOnIlluminationConstraintProxy(SearchWindow("2024 MAR 1", "2024 MAR 10"), 301, "SUN", 399,
                                                          "NOT_A_FRAME_668", geodetic, "INCIDENCE", "<",
                                                          IO::Astrodynamics::Constants::PI2, 0.0, "NONE", 3600.0, "Ellipsoid",
                                                          windows, 1000, &windowCount));
    ASSERT_NE(nullptr, std::strstr(GetLastErrorProxy(), "NOT_A_FRAME_668"));
    AssertNoWindowWritten(windows);
}

TEST(API, FindWindowsInFieldOfViewConstraintProxyWithoutIk)
{
    IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
    FillWindows(windows);
    ASSERT_FALSE(FindWindowsInFieldOfViewConstraintProxy(SearchWindow("2024 MAR 1", "2024 MAR 10"), -999, -999123, 301,
                                                         "IAU_MOON", "ELLIPSOID", "NONE", 3600.0, windows, 1000, &windowCount));
    ASSERT_NE(nullptr, std::strstr(GetLastErrorProxy(), "INS-999123_FOV_FRAME"));
    AssertNoWindowWritten(windows);
}


TEST(API, ReadEphemerisProxy)
{
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = 0.0;
    searchWindow.end = 100.0;

    IO::Astrodynamics::API::DTO::StateVectorDTO sv[5000];
    ASSERT_TRUE(ReadEphemerisOverWindow(searchWindow, 399, 301, "J2000", "LT", 10.0, sv));
    ASSERT_DOUBLE_EQ(-291569264.48965073, sv[0].position.x);
    ASSERT_DOUBLE_EQ(-266709187.1624887, sv[0].position.y);
    ASSERT_DOUBLE_EQ(-76099155.244104564, sv[0].position.z);
    ASSERT_DOUBLE_EQ(643.53061483971885, sv[0].velocity.x);
    ASSERT_DOUBLE_EQ(-666.08181440799092, sv[0].velocity.y);
    ASSERT_DOUBLE_EQ(-301.32283209101018, sv[0].velocity.z);
    ASSERT_DOUBLE_EQ(399, sv[0].centerOfMotionId);
    ASSERT_STREQ("J2000", sv[0].inertialFrame);
    ASSERT_DOUBLE_EQ(0.0, sv[0].epoch);
}

// A negative number of epochs: false with the message, nothing read (#563: before, a window of more than 10000 steps)
TEST(API, ReadEphemerisProxyException)
{
    const double epoch{0.0};
    IO::Astrodynamics::API::DTO::StateVectorDTO sv[1];
    ASSERT_FALSE(ReadEphemerisProxy(&epoch, -1, 399, 301, "J2000", "LT", sv));
    ASSERT_STREQ("The number of epochs must not be negative", GetLastErrorProxy());
    IO::Astrodynamics::API::DTO::StateOrientationDTO so[1];
    ASSERT_FALSE(ReadOrientationProxy(&epoch, -1, -172, 0.0, "J2000", so));
    ASSERT_STREQ("The number of epochs must not be negative", GetLastErrorProxy());
}

// #563: the read proxies stepped their epoch by epoch += step over a window, so that sample i drifted from start + i·step
// (1.43e-4 s after 6000 steps of 0.1 s) and the last epoch could be dropped. They read at the caller's epochs: 6001 epochs
// 0.1 s apart from 2026-04-01 00:00:00 TDB, each state labelled with its epoch and equal to the read of that epoch alone
TEST(API, ReadEphemerisProxyReadsAtTheGivenEpochs)
{
    std::vector<double> epochs(6001);
    for (size_t i = 0; i < epochs.size(); ++i)
    {
        epochs[i] = 828273600.0 + static_cast<double>(i) / 10.0;
    }
    std::vector<IO::Astrodynamics::API::DTO::StateVectorDTO> sv(epochs.size());
    ASSERT_TRUE(ReadEphemerisProxy(epochs.data(), static_cast<int>(epochs.size()), 399, 301, "J2000", "LT", sv.data())) << GetLastErrorProxy();
    for (size_t i = 0; i < epochs.size(); ++i)
    {
        ASSERT_EQ(epochs[i], sv[i].epoch);
        const auto single = ReadEphemerisAtGivenEpochProxy(epochs[i], 399, 301, "J2000", "LT");
        ASSERT_EQ(single.position.x, sv[i].position.x);
        ASSERT_EQ(single.position.y, sv[i].position.y);
        ASSERT_EQ(single.position.z, sv[i].position.z);
        ASSERT_EQ(single.velocity.x, sv[i].velocity.x);
        ASSERT_EQ(single.velocity.y, sv[i].velocity.y);
        ASSERT_EQ(single.velocity.z, sv[i].velocity.z);
    }
}

// #971: the proxies read with spkez_c and the integer identifiers, spkezr_c without the translation of the names it was
// handed (std::to_string of the same identifiers): the same states, bit for bit, and the same messages. The comparison
// with spkezr_c calls CSPICE directly, which links on Linux and macOS only (CMakeLists.txt of the tests): on Windows the
// reads and the message are checked alone
TEST(API, ReadEphemerisProxyIsSpkezrOfTheIdentifiers)
{
    const double epoch{809395200.0}; // 2025 AUG 25 12:00:00 TDB
    const char *aberrations[] = {"NONE", "LT", "LT+S", "CN", "CN+S", "XLT", "XLT+S", "XCN", "XCN+S"};
    const int pairs[][2] = {{399, 301}, {301, 399}, {10, 399}, {0, 3}};
    for (const auto &pair : pairs)
    {
        for (const auto *aberration : aberrations)
        {
            for (const auto *frame : {"J2000", "ECLIPJ2000", "IAU_EARTH"})
            {
                const auto state = ReadEphemerisAtGivenEpochProxy(epoch, pair[0], pair[1], frame, aberration);
                ASSERT_TRUE(std::isfinite(state.position.x) && std::isfinite(state.velocity.z))
                    << pair[0] << " " << pair[1] << " " << aberration << " " << frame << ": " << GetLastErrorProxy();
#if !defined(_WIN32)
                SpiceDouble expected[6], lt;
                spkezr_c(std::to_string(pair[1]).c_str(), epoch, frame, aberration, std::to_string(pair[0]).c_str(), expected, &lt);
                ASSERT_FALSE(failed_c());
                ASSERT_EQ(expected[0] * 1000.0, state.position.x) << pair[0] << " " << pair[1] << " " << aberration << " " << frame;
                ASSERT_EQ(expected[1] * 1000.0, state.position.y);
                ASSERT_EQ(expected[2] * 1000.0, state.position.z);
                ASSERT_EQ(expected[3] * 1000.0, state.velocity.x);
                ASSERT_EQ(expected[4] * 1000.0, state.velocity.y);
                ASSERT_EQ(expected[5] * 1000.0, state.velocity.z);
#endif
            }
        }
    }

    // The message of a read past the coverage names the bodies by their identifiers and names, and the epoch
    const auto state = ReadEphemerisAtGivenEpochProxy(5.0e9, 10, 399, "J2000", "NONE");
    ASSERT_TRUE(std::isnan(state.position.x));
    const std::string message = GetLastErrorProxy();
    ASSERT_NE(std::string::npos, message.find("the state of 399 (EARTH) relative to 10 (SUN) at the ephemeris epoch 2158 JUN 11 20:53:20.000"))
        << message;
#if !defined(_WIN32)
    SpiceDouble expected[6], lt;
    spkezr_c("399", 5.0e9, "J2000", "NONE", "10", expected, &lt);
    ASSERT_TRUE(failed_c());
    SpiceChar spkezrMessage[SPICE_ERROR_LMSGLN];
    getmsg_c("LONG", SPICE_ERROR_LMSGLN, spkezrMessage);
    reset_c();
    ASSERT_STREQ(spkezrMessage, message.c_str());
#endif
}

// A window read past the coverage names the first failed epoch, where SpiceAPI stops (#714, decision 1 of #719, decided
// by S. Guillet, 2026-11-17; before, the message of each failed epoch replaced the earlier one, so the last was named).
// de440s covers the Sun up to 2150 JAN 22 00:00:00 TDB (spkcov_c), so of the epochs every 12 h from 2150 JAN 20 TDB the
// read at 2150 JAN 22 00:00 is the last one SPICE gives and 2150 JAN 22 12:00 the first one it cannot
TEST(API, ReadEphemerisProxyPastTheCoverageNamesTheFirstFailedEpoch)
{
    IO::Astrodynamics::API::DTO::StateVectorDTO sv[11];
    ReadEphemerisOverWindow(SearchWindow("2150 JAN 20 00:00:00 TDB", "2150 JAN 25 00:00:00 TDB"), 399, 10, "J2000", "NONE",
                       43200.0, sv);
    ASSERT_TRUE(std::isfinite(sv[4].position.x));
    ASSERT_TRUE(std::isnan(sv[5].position.x));
    ASSERT_TRUE(std::isnan(sv[10].position.x));
    const std::string message = GetLastErrorProxy();
    ASSERT_NE(std::string::npos, message.find("Insufficient ephemeris data")) << message;
    ASSERT_NE(std::string::npos, message.find("2150 JAN 22 12:00:00.000")) << message;
    ASSERT_EQ(std::string::npos, message.find("2150 JAN 25")) << message;
}

TEST(API, ReadSpacecraftOrientationProxyException)
{
    IO::Astrodynamics::API::DTO::WindowDTO searchWindow{};
    searchWindow.start = 0.0;
    searchWindow.end = 9.0;

    IO::Astrodynamics::API::DTO::StateOrientationDTO so[10];
    ASSERT_FALSE(ReadOrientationOverWindow(searchWindow, -172, 10.0 * std::pow(2.0, ClockAccuracy), "J2000", 1.0, so));
    ASSERT_STRNE("", GetLastErrorProxy());
}

TEST(API, Version)
{
    const char* res = GetSpiceVersionProxy();
    ASSERT_STREQ("CSPICE_N0067", res);
    free((void*)res);
}

TEST(API, WriteEphemeris)
{
    const int size = 10;
    IO::Astrodynamics::API::DTO::StateVectorDTO sv[size];
    for (int i = 0; i < size; ++i)
    {
        sv[i].position.x = 6800 + i;
        sv[i].position.y = i;
        sv[i].position.z = i;
        sv[i].velocity.x = i;
        sv[i].velocity.y = 8.0 + i * 0.001;
        sv[i].velocity.z = i;
        sv[i].epoch = i;
        sv[i].centerOfMotionId = 399;
        sv[i].SetFrame("J2000");
    }

    //Write ephemeris file
    WriteEphemerisProxy("EphemerisTestFile.spk", -135, sv, size);

    //Load ephemeris file
    LoadKernelsProxy("EphemerisTestFile.spk");

    IO::Astrodynamics::API::DTO::WindowDTO window{};
    window.start = 0.0;
    window.end = 9.0;
    IO::Astrodynamics::API::DTO::StateVectorDTO svresult[size];
    ReadEphemerisOverWindow(window, 399, -135, "J2000", "NONE", 1.0, svresult);
    for (int i = 0; i < size; ++i)
    {
        ASSERT_DOUBLE_EQ(svresult[i].position.x, 6800 + i);
        ASSERT_DOUBLE_EQ(svresult[i].position.y, i);
        ASSERT_DOUBLE_EQ(svresult[i].position.z, i);
        ASSERT_DOUBLE_EQ(svresult[i].velocity.x, i);
        ASSERT_DOUBLE_EQ(svresult[i].velocity.y, 8 + i * 0.001);
        ASSERT_DOUBLE_EQ(svresult[i].velocity.z, i);
        ASSERT_DOUBLE_EQ(svresult[i].epoch, i);
        ASSERT_EQ(svresult[i].centerOfMotionId, 399);
        ASSERT_STREQ(svresult[i].inertialFrame, "J2000");
    }
}

TEST(API, WriteOrientation)
{
    const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbitalParams = std::make_unique<
        IO::Astrodynamics::OrbitalParameters::StateVector>(earth,
                                                           IO::Astrodynamics::Math::Vector3D(
                                                               6800000.0,
                                                               0.0, 0.0),
                                                           IO::Astrodynamics::Math::Vector3D(
                                                               0.0,
                                                               8000.0,
                                                               0.0),
                                                           IO::Astrodynamics::Time::TDB(
                                                               0.0s),
                                                           IO::Astrodynamics::Frames::InertialFrames::ICRF());
    IO::Astrodynamics::Body::Spacecraft::Spacecraft spc(-175, "SPC000", 1000.0, 3000.0, std::string(SpacecraftPath),
                                                        std::move(orbitalParams));
    const int size = 10;
    IO::Astrodynamics::API::DTO::StateOrientationDTO sv[size];
    for (int i = 0; i < size; ++i)
    {
        sv[i].orientation.w = i;
        sv[i].orientation.x = 1 + i * 0.1;
        sv[i].orientation.y = 1 + i * 0.2;
        sv[i].orientation.z = 1 + i * 0.3;
        sv[i].angularVelocity.x = 0.0;
        sv[i].angularVelocity.y = 0.0;
        sv[i].angularVelocity.z = 0.0;
        sv[i].epoch = i;
        sv[i].SetFrame("J2000");
    }

    //Write ephemeris file
    WriteOrientationProxy((std::string(SpacecraftPath) + "/OrientationTestFile.ck").c_str(), -175, sv, size);

    //Load ephemeris file
    LoadKernelsProxy((std::string(SpacecraftPath) + "/OrientationTestFile.ck").c_str());

    IO::Astrodynamics::API::DTO::WindowDTO window{};
    window.start = 0.0;
    window.end = 9.0;
    IO::Astrodynamics::API::DTO::StateOrientationDTO soresult[size];
    ReadOrientationOverWindow(window, -175, 0.0, "J2000", 1.0, soresult);

    ASSERT_DOUBLE_EQ(soresult[0].orientation.w, 0.0);
    ASSERT_DOUBLE_EQ(soresult[0].orientation.x, -0.57735026918962573);
    ASSERT_DOUBLE_EQ(soresult[0].orientation.y, -0.57735026918962573);
    ASSERT_DOUBLE_EQ(soresult[0].orientation.z, -0.57735026918962573);
    ASSERT_DOUBLE_EQ(soresult[0].angularVelocity.x, 0.0);
    ASSERT_DOUBLE_EQ(soresult[0].angularVelocity.y, 0.0);
    ASSERT_DOUBLE_EQ(soresult[0].angularVelocity.z, 0.0);
    ASSERT_DOUBLE_EQ(soresult[0].epoch, 0);
    ASSERT_STREQ(soresult[0].frame, "J2000");

    ASSERT_DOUBLE_EQ(soresult[4].orientation.w, 0.78386180166962049);
    ASSERT_DOUBLE_EQ(soresult[4].orientation.x, 0.27435163058436718);
    ASSERT_DOUBLE_EQ(soresult[4].orientation.y, 0.35273781075132921);
    ASSERT_DOUBLE_EQ(soresult[4].orientation.z, 0.43112399091829129);
    ASSERT_DOUBLE_EQ(soresult[4].angularVelocity.x, 0.0);
    ASSERT_DOUBLE_EQ(soresult[4].angularVelocity.y, 0.0);
    ASSERT_DOUBLE_EQ(soresult[4].angularVelocity.z, 0.0);
    ASSERT_DOUBLE_EQ(soresult[4].epoch, 4);
    ASSERT_STREQ(soresult[4].frame, "J2000");

    ASSERT_DOUBLE_EQ(soresult[9].orientation.w, 0.87358057364767872);
    ASSERT_DOUBLE_EQ(soresult[9].orientation.x, 0.18442256554784328);
    ASSERT_DOUBLE_EQ(soresult[9].orientation.y, 0.27178062291261118);
    ASSERT_DOUBLE_EQ(soresult[9].orientation.z, 0.359138680277379);
    ASSERT_DOUBLE_EQ(soresult[9].angularVelocity.x, 0.0);
    ASSERT_DOUBLE_EQ(soresult[9].angularVelocity.y, 0.0);
    ASSERT_DOUBLE_EQ(soresult[9].angularVelocity.z, 0.0);
    ASSERT_DOUBLE_EQ(soresult[9].epoch, 9);
    ASSERT_STREQ(soresult[9].frame, "J2000");
}

TEST(API, GetBodyInformation)
{
    auto res = GetCelestialBodyInfoProxy(399);
    ASSERT_EQ(399, res.Id);
    ASSERT_EQ(10, res.CenterOfMotionId);
    ASSERT_STREQ("EARTH", res.Name);
    ASSERT_EQ(13000, res.FrameId);
    ASSERT_STREQ("ITRF93", res.FrameName);
    ASSERT_DOUBLE_EQ(398600435436095.94, res.GM);
    ASSERT_DOUBLE_EQ(6378136.5999999998, res.Radii.x);
    ASSERT_DOUBLE_EQ(6378136.5999999998, res.Radii.y);
    ASSERT_DOUBLE_EQ(6356751.9000000002, res.Radii.z);
    ASSERT_DOUBLE_EQ(0.00108262998905, res.J2);
    ASSERT_DOUBLE_EQ(-2.5321530600000001e-06, res.J3);
    ASSERT_DOUBLE_EQ(-1.6109876100000001e-06, res.J4);
}

TEST(API, GetBodyInformationWithoutJ)
{
    auto res = GetCelestialBodyInfoProxy(301);
    ASSERT_EQ(301, res.Id);
    ASSERT_EQ(399, res.CenterOfMotionId);
    ASSERT_STREQ("MOON", res.Name);
    ASSERT_EQ(31001, res.FrameId);
    ASSERT_STREQ("MOON_ME", res.FrameName);
    ASSERT_DOUBLE_EQ(4902800066163.7959, res.GM);
    ASSERT_DOUBLE_EQ(1737400, res.Radii.x);
    ASSERT_DOUBLE_EQ(1737400, res.Radii.y);
    ASSERT_DOUBLE_EQ(1737400, res.Radii.z);
    ASSERT_TRUE(std::isnan(res.J2));
    ASSERT_TRUE(std::isnan(res.J3));
    ASSERT_TRUE(std::isnan(res.J4));
}

// What the library reads from the kernel pool is checked against the text of the kernels of Data/SolarSystem, as
// KernelTextValues does in the .NET tests (#672). The test executable links no CSPICE of its own (IO.Astrodynamics links it
// PRIVATE, #668 second round; before, on Windows, where the DLL exports none of cspice.lib, it linked its own copy, whose
// kernel pool was empty and whose error state was its own). The built-in body names and frames these tests expect are NAIF's
// (Frames Required Reading, PCK-based frames built into SPICE; NAIF IDs Required Reading), asserted as literals on every
// platform; on Linux and macOS, where the shared library exports the CSPICE routines it contains, they are also read through
// cnmfrm_c and bodc2n_c, which bind to the library's own CSPICE. The Windows DLL exports only the proxies, so these calls are
// not compiled there.

// The values of a kernel variable in the data of a text kernel of Data/SolarSystem, read without SPICE: an assignment "="
// replaces them, "+=" appends to them; the values, in parentheses or not, separated by blanks or commas, a Fortran exponent
// D read as E. Empty when the kernel does not assign the variable
static std::vector<double> KernelTextValues(const std::string &kernel, const std::string &name)
{
    std::ifstream file(std::string(SolarSystemKernelPath) + "/" + kernel);
    if (!file.is_open())
    {
        ADD_FAILURE() << "Kernel not found: " << kernel;
        return {};
    }
    std::vector<double> values;
    bool inData{false};
    bool inValues{false};
    bool inParentheses{false};
    std::string line;
    while (std::getline(file, line))
    {
        const auto first = line.find_first_not_of(" \t\r");
        const std::string content = first == std::string::npos ? std::string{} : line.substr(first);
        if (content.rfind("\\begindata", 0) == 0 || content.rfind("\\begintext", 0) == 0)
        {
            inData = content.rfind("\\begindata", 0) == 0;
            continue;
        }
        if (!inData)
        {
            continue;
        }
        std::string text;
        if (inValues)
        {
            text = content;
        } else
        {
            const auto end = content.find_first_of(" \t+=");
            if (content.substr(0, end) != name)
            {
                continue;
            }
            const auto equal = content.find('=', end);
            if (equal == std::string::npos)
            {
                continue;
            }
            if (content.find('+', end) >= equal)
            {
                values.clear();
            }
            text = content.substr(equal + 1);
            const auto open = text.find_first_not_of(" \t\r");
            inParentheses = open != std::string::npos && text[open] == '(';
            inValues = true;
        }
        const auto close = text.find(')');
        inValues = inParentheses && close == std::string::npos;
        text = text.substr(0, close);
        for (auto &c: text)
        {
            if (c == '(' || c == ',' || c == '\r')
            {
                c = ' ';
            } else if (c == 'D' || c == 'd')
            {
                c = 'E';
            }
        }
        std::istringstream stream(text);
        stream.imbue(std::locale::classic());
        double value{};
        while (stream >> value)
        {
            values.push_back(value);
        }
    }
    return values;
}

// The number of doubles between two finite doubles of the same sign (0 when equal)
static std::int64_t UlpDistance(double a, double b)
{
    if (a == b)
    {
        return 0;
    }
    std::int64_t x{}, y{};
    std::memcpy(&x, &a, sizeof a);
    std::memcpy(&y, &b, sizeof b);
    return std::llabs(x - y);
}

// The bound, in ulp, of a GM the library reads through CSPICE against the kernel text parsed by the C++ library (correctly
// rounded): CSPICE's parse of the decimal text is not. bodvcd_c on gm_de431.tpc, times 1e9, is 0 or 1 ulp from it for the
// barycentres 1 to 9, Pallas, Nix, the Earth and the Moon, 4 for the Sun and for the sum over 1 to 10 (Linux x64,
// 2026-11-14). The tests print each body's ulp (MEASURE #672): at worst 4 ulp on Linux, 4 on Windows and 5 on macOS
// arm64, the sum over 1 to 10 on each (build-native jobs of CI run 43602458842 at 33b9faf, 2026-11-14; the macOS x64
// job cross-compiles on the arm64 runner and does not run the C++ tests); twice that worst
inline constexpr std::int64_t SpiceParseUlps = 10;

// The GM against the text of gm_de431.tpc, no radii where pck00011.tpc has none, and the built-in body-fixed frame given by
// CSPICE, not through the proxy nor CelestialBody::ReadGM (#672)
static void ExpectBodyReadAsKernels(int id, const char *name, const char *frameName, int frameId)
{
    const auto gm = KernelTextValues("gm_de431.tpc", "BODY" + std::to_string(id) + "_GM");
    ASSERT_EQ(1u, gm.size());
    ASSERT_TRUE(KernelTextValues("pck00011.tpc", "BODY" + std::to_string(id) + "_RADII").empty());
#if !defined(_WIN32)
    SpiceInt frcode{};
    SpiceChar frname[32]{};
    SpiceBoolean frameFound{false};
    cnmfrm_c(name, 32, &frcode, frname, &frameFound);
    ASSERT_TRUE(frameFound);
    ASSERT_STREQ(frameName, frname);
    ASSERT_EQ(frameId, frcode);
#endif

    auto res = GetCelestialBodyInfoProxy(id);
    ASSERT_EQ(id, res.Id);
    ASSERT_STREQ(name, res.Name);
    const auto ulps = UlpDistance(gm[0] * 1E+09, res.GM);
    std::cout << "MEASURE #672 GM of " << id << " from gm_de431.tpc's text, ulp: " << ulps << std::endl;
    ASSERT_LE(ulps, SpiceParseUlps);
    ASSERT_EQ(0.0, res.Radii.x);
    ASSERT_EQ(0.0, res.Radii.y);
    ASSERT_EQ(0.0, res.Radii.z);
    ASSERT_STREQ(frameName, res.FrameName);
    ASSERT_EQ(frameId, res.FrameId);
}

TEST(API, GetBodyInformationGmWithoutRadii)
{
    // A GM in gm_de431.tpc, no RADII in pck00011.tpc: before #672 the failed RADII read left GM 0 and the frame unread
    ExpectBodyReadAsKernels(2000002, "PALLAS", "IAU_PALLAS", 10102);
    ExpectBodyReadAsKernels(902, "NIX", "IAU_NIX", 10108);
}

TEST(API, GetBodyInformationRadiiWithoutGm)
{
    // BODY507_RADII = (40 40 40) km in pck00011.tpc, no BODY507_GM in gm_de431.tpc
    ASSERT_TRUE(KernelTextValues("gm_de431.tpc", "BODY507_GM").empty());
    ASSERT_EQ((std::vector<double>{40.0, 40.0, 40.0}), KernelTextValues("pck00011.tpc", "BODY507_RADII"));
#if !defined(_WIN32)
    SpiceInt frcode{};
    SpiceChar frname[32]{};
    SpiceBoolean frameFound{false};
    cnmfrm_c("ELARA", 32, &frcode, frname, &frameFound);
    ASSERT_TRUE(frameFound);
    ASSERT_STREQ("IAU_ELARA", frname);
    ASSERT_EQ(10029, frcode);
#endif

    auto res = GetCelestialBodyInfoProxy(507);
    ASSERT_EQ(507, res.Id);
    ASSERT_STREQ("ELARA", res.Name);
    ASSERT_EQ(0.0, res.GM);
    ASSERT_EQ(40000.0, res.Radii.x);
    ASSERT_EQ(40000.0, res.Radii.y);
    ASSERT_EQ(40000.0, res.Radii.z);
    ASSERT_STREQ("IAU_ELARA", res.FrameName);
    ASSERT_EQ(10029, res.FrameId);
}

TEST(API, GetBodyInformationSolarSystemBarycenterGm)
{
    // The GM of the solar system barycentre is the sum of the GM of the barycentres 1 to 9 and of the Sun
    double expected{};
    for (int i = 1; i <= 10; ++i)
    {
        const auto gm = KernelTextValues("gm_de431.tpc", "BODY" + std::to_string(i) + "_GM");
        ASSERT_EQ(1u, gm.size());
        expected += gm[0] * 1E+09;
    }

    auto res = GetCelestialBodyInfoProxy(0);
    ASSERT_EQ(0, res.Id);
    ASSERT_STREQ("SOLAR SYSTEM BARYCENTER", res.Name);
    const auto ulps = UlpDistance(expected, res.GM);
    std::cout << "MEASURE #672 GM of 0 from gm_de431.tpc's text (the sum over 1 to 10), ulp: " << ulps << std::endl;
    ASSERT_LE(ulps, SpiceParseUlps);
    ASSERT_STREQ("", res.FrameName);
}

TEST(API, GetBodyInformationBarycenter)
{
#if !defined(_WIN32)
    SpiceInt frcode{};
    SpiceChar frname[32]{};
    SpiceBoolean frameFound{true};
    cnmfrm_c("EARTH BARYCENTER", 32, &frcode, frname, &frameFound);
    ASSERT_FALSE(frameFound);
#endif

    // A named body first, so that the stack holds its frame name
    auto earth = GetCelestialBodyInfoProxy(399);
    ASSERT_STREQ("ITRF93", earth.FrameName);
    auto res = GetCelestialBodyInfoProxy(3);
    ASSERT_EQ(3, res.Id);
    ASSERT_STREQ("EARTH BARYCENTER", res.Name);
    ASSERT_STREQ("", res.FrameName);
    ASSERT_EQ(0, res.FrameId);
}

TEST(API, GetBodyInformationInvalidId)
{
    for (int id: {398, 12345678})
    {
#if !defined(_WIN32)
        SpiceChar name[32]{};
        SpiceBoolean found{true};
        bodc2n_c(id, 32, name, &found);
        ASSERT_FALSE(found);
#endif

        // A named body first, so that the stack holds its name and frame name
        auto earth = GetCelestialBodyInfoProxy(399);
        ASSERT_STREQ("EARTH", earth.Name);
        auto res = GetCelestialBodyInfoProxy(id);
        ASSERT_EQ(-1, res.Id);
        ASSERT_STREQ("", res.Name);
        ASSERT_STREQ("", res.FrameName);
        ASSERT_EQ(0, res.FrameId);
        ASSERT_EQ(0.0, res.GM);
        ASSERT_EQ(0.0, res.Radii.x);
        ASSERT_EQ(0.0, res.Radii.y);
        ASSERT_EQ(0.0, res.Radii.z);
    }
}

TEST(API, TransformFrame)
{
    auto res = TransformFrameProxy(IO::Astrodynamics::Frames::InertialFrames::ICRF().GetName().c_str(), "ITRF93", 0.0);
    ASSERT_NEAR(0.76713121189662548, res.Rotation.w, 1E-09);
    ASSERT_NEAR(-1.8618846012434252e-05, res.Rotation.x, 1E-09);
    ASSERT_NEAR(8.468919252183845e-07, res.Rotation.y, 1E-09);
    ASSERT_NEAR(0.64149022080358797, res.Rotation.z, 1E-09);
    ASSERT_NEAR(-1.9637714059853662e-09, res.AngularVelocity.x, 1E-09);
    ASSERT_NEAR(-2.0389340573814659e-09, res.AngularVelocity.y, 1E-09);
    ASSERT_NEAR(7.2921150642488516e-05, res.AngularVelocity.z, 1E-09);
}

// The batched transformations are those of TransformFrameProxy, epoch by epoch, to the bit (#966)
TEST(API, TransformFramesIsTransformFrameAtEachEpoch)
{
    const int count = 1500;
    std::vector<double> epochs(count);
    for (int i = 0; i < count; ++i)
    {
        epochs[i] = 60.0 * i + 0.25 * (i % 7);
    }
    std::vector<IO::Astrodynamics::API::DTO::FrameTransformationDTO> batch(count);
    ASSERT_TRUE(TransformFramesProxy("ITRF93", "J2000", epochs.data(), count, batch.data())) << GetLastErrorProxy();
    for (int i = 0; i < count; ++i)
    {
        const auto single = TransformFrameProxy("ITRF93", "J2000", epochs[i]);
        ASSERT_EQ(0, std::memcmp(&single.Rotation, &batch[i].Rotation, sizeof(single.Rotation))) << i;
        ASSERT_EQ(0, std::memcmp(&single.AngularVelocity, &batch[i].AngularVelocity, sizeof(single.AngularVelocity))) << i;
    }
    ASSERT_TRUE(TransformFramesProxy("ITRF93", "J2000", epochs.data(), 0, batch.data()));
}

// False at the first epoch SPICE fails, with its message, the transformations from it on not written (#966)
TEST(API, TransformFramesStopsAtTheFirstFailedEpoch)
{
    // earth_latest_high_prec.bpc does not cover 2160: the second epoch fails
    const double epochs[3]{0.0, IO::Astrodynamics::Time::TDB("2160 MAR 1").GetSecondsFromJ2000().count(), 0.0};
    IO::Astrodynamics::API::DTO::FrameTransformationDTO batch[3]{};
    batch[2].Rotation.w = 42.0;
    ASSERT_FALSE(TransformFramesProxy("ITRF93", "J2000", epochs, 3, batch));
    const std::string message = GetLastErrorProxy();
    ASSERT_FALSE(message.empty());
    ASSERT_EQ(42.0, batch[2].Rotation.w);
    const auto first = TransformFrameProxy("ITRF93", "J2000", 0.0);
    ASSERT_EQ(0, std::memcmp(&first.Rotation, &batch[0].Rotation, sizeof(first.Rotation)));

    ASSERT_FALSE(TransformFramesProxy("NOT_A_FRAME_966", "J2000", epochs, 1, batch));
    ASSERT_NE(std::string::npos, std::string(GetLastErrorProxy()).find("NOT_A_FRAME_966"));
    ASSERT_FALSE(TransformFramesProxy("ITRF93", "J2000", epochs, -1, batch));
    ASSERT_STREQ("The number of epochs must not be negative", GetLastErrorProxy());

    // Nothing left pending: the next call succeeds
    ASSERT_TRUE(TransformFramesProxy("ITRF93", "J2000", epochs, 1, batch)) << GetLastErrorProxy();
}

// The list of kernels SPICE holds, through KernelCountProxy and KernelEntryProxy (#966): every file of it exists, of a kind of
// kdata_c's, and a file loaded is its last entry, gone once unloaded (the library's own CSPICE: on Windows a direct CSPICE call
// of the tests binds to their own copy)
TEST(API, KernelEntriesListTheLoadedKernels)
{
    const int count = KernelCountProxy();
    ASSERT_GT(count, 0);
    const std::string kinds = " SPK CK PCK DSK EK TEXT META ";
    for (int i = 0; i < count; ++i)
    {
        char file[256]{}, type[32]{}, source[256]{};
        ASSERT_TRUE(KernelEntryProxy(i, file, sizeof(file), type, sizeof(type), source, sizeof(source)));
        ASSERT_TRUE(std::filesystem::exists(file)) << file;
        ASSERT_NE(std::string::npos, kinds.find(" " + std::string(type) + " ")) << type;
    }
    char file[256]{}, type[32]{}, source[256]{};
    ASSERT_FALSE(KernelEntryProxy(count, file, sizeof(file), type, sizeof(type), source, sizeof(source)));
    ASSERT_FALSE(KernelEntryProxy(-1, file, sizeof(file), type, sizeof(type), source, sizeof(source)));

    const auto kernel = std::filesystem::temp_directory_path() / "ioa_966_kernel_entries.tk";
    {
        std::ofstream text(kernel);
        text << "KPL/PCK\n\\begindata\nIOA_966_KERNEL_ENTRIES = 1\n\\begintext\n";
    }
    ASSERT_TRUE(LoadKernelsProxy(kernel.string().c_str())) << GetLastErrorProxy();
    ASSERT_EQ(count + 1, KernelCountProxy());
    ASSERT_TRUE(KernelEntryProxy(count, file, sizeof(file), type, sizeof(type), source, sizeof(source)));
    ASSERT_EQ(kernel.string(), std::string(file));
    ASSERT_STREQ("TEXT", type);
    ASSERT_STREQ("", source);
    ASSERT_TRUE(UnloadKernelsProxy(kernel.string().c_str())) << GetLastErrorProxy();
    ASSERT_EQ(count, KernelCountProxy());
    std::filesystem::remove(kernel);
}

// The path of the native library is a file whose name holds the library's (#966)
TEST(API, NativeLibraryPathIsTheLoadedLibrary)
{
    char path[4096]{};
    ASSERT_TRUE(NativeLibraryPathProxy(path, sizeof(path)));
    ASSERT_TRUE(std::filesystem::exists(path)) << path;
    ASSERT_NE(std::string::npos, std::filesystem::path(path).filename().string().find("IO.Astrodynamics")) << path;
    char small[2]{};
    ASSERT_FALSE(NativeLibraryPathProxy(small, sizeof(small)));
    ASSERT_FALSE(NativeLibraryPathProxy(nullptr, 10));
}

TEST(API, TransformFrameTeme)
{
    const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    std::string lines[3]{
        "CZ-3C DEB", "1 39348U 10057N   24238.91466777  .00000306  00000-0  19116-2 0  9995",
        "2 39348  20.0230 212.2863 7218258 312.9449   5.6833  2.25781763 89468"
    };

    IO::Astrodynamics::Time::UTC utc("2024-8-26T22:34:20.00000Z");


    IO::Astrodynamics::OrbitalParameters::TLE tle(earth, lines);
    auto satSvTEME = tle.ToStateVector(utc.ToTDB());
    auto res = TransformFrameProxy(satSvTEME.GetFrame().GetName().c_str(), "J2000",
                                   utc.ToTDB().GetSecondsFromJ2000().count());
    IO::Astrodynamics::Math::Quaternion q(res.Rotation.w, res.Rotation.x, res.Rotation.y, res.Rotation.z);
    IO::Astrodynamics::Math::Vector3D v(res.AngularVelocity.x, res.AngularVelocity.y, res.AngularVelocity.z);

    auto resPosition = satSvTEME.GetPosition().Rotate(q);
    auto resVelocity = satSvTEME.GetVelocity().Rotate(q) - v.CrossProduct(resPosition);

    ASSERT_NEAR(resPosition.GetX(), 32718534.030244593, 1E-06);
    ASSERT_NEAR(resPosition.GetY(), -17501127.803996515, 1E-06);
    ASSERT_NEAR(resPosition.GetZ(), 11592995.3105345, 1E-06);
    ASSERT_NEAR(resVelocity.GetX(), 1808.0437338563306, 1E-06);
    ASSERT_NEAR(resVelocity.GetY(), 998.49491137687698, 1E-06);
    ASSERT_NEAR(resVelocity.GetZ(), 29.876025979417708, 1E-06);
}

TEST(API, ConvertTLEToStateVectorProxy)
{
    IO::Astrodynamics::Time::TDB epoch("2021-01-20T18:50:13.663106");
    auto stateVector = ConvertTLEToStateVectorProxy("ISS",
                                                    "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
                                                    "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703",
                                                    epoch.GetSecondsFromJ2000().count());
    ASSERT_DOUBLE_EQ(4363669.2613373389, stateVector.position.x);
    ASSERT_DOUBLE_EQ(-3627809.912410662, stateVector.position.y);
    ASSERT_DOUBLE_EQ(-3747415.4653566754, stateVector.position.z);
    ASSERT_DOUBLE_EQ(5805.8241824895995, stateVector.velocity.x);
    ASSERT_DOUBLE_EQ(2575.7226437161635, stateVector.velocity.y);
    ASSERT_DOUBLE_EQ(4271.5974622410786, stateVector.velocity.z);
    ASSERT_DOUBLE_EQ(664440682.84760022, stateVector.epoch);
}

TEST(API, GetTLEElementsProxy)
{
    auto res = GetTLEElementsProxy("ISS",
                                   "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
                                   "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
    ASSERT_DOUBLE_EQ(6803376.2171725659, res.A);
    ASSERT_DOUBLE_EQ(4.9299999999999999e-05, res.E);
    ASSERT_DOUBLE_EQ(0.9013281683026676, res.I);
    ASSERT_DOUBLE_EQ(6.1615568022666061, res.O);
    ASSERT_DOUBLE_EQ(5.6003339639830649, res.W);
    ASSERT_DOUBLE_EQ(0.68479738531249512, res.M);
    ASSERT_DOUBLE_EQ(664419082.8475914, res.Epoch);
    ASSERT_DOUBLE_EQ(5.06539394194257e-10, res.BalisticCoefficient);
    ASSERT_DOUBLE_EQ(0.0001027, res.DragTerm);
    ASSERT_DOUBLE_EQ(0.0, res.SecondDerivativeOfMeanMotion);
}

TEST(API, ConvertConicOrbitalElementsToStateVector)
{
    double perifocalDist = std::sqrt(std::pow(-6.116559469556896E+06, 2) + std::pow(-1.546174698676721E+06, 2) +
        std::pow(2.521950157430313E+06, 2));

    IO::Astrodynamics::API::DTO::ConicOrbitalElementsDTO conics;
    conics.SetFrame(IO::Astrodynamics::Frames::InertialFrames::ICRF().ToCharArray());
    conics.epoch = 663724800.00001490; //"2021-01-12T11:58:50.816" UTC
    conics.meanAnomaly = 4.541224977546975E+01 * IO::Astrodynamics::Constants::DEG_RAD;
    conics.periapsisArgument = 1.062574316262159E+02 * IO::Astrodynamics::Constants::DEG_RAD;
    conics.ascendingNodeLongitude = 3.257605322534260E+01 * IO::Astrodynamics::Constants::DEG_RAD;
    conics.inclination = 5.171921958517460E+01 * IO::Astrodynamics::Constants::DEG_RAD;
    conics.eccentricity = 1.353139738203394E-03;
    conics.perifocalDistance = perifocalDist;
    conics.centerOfMotionId = 399;

    auto sv = ConvertConicElementsToStateVectorProxy(conics);

    //Low accuracy due to conical propagation
    ASSERT_NEAR(-6.116559469556896E+06, sv.position.x, 3e3);
    ASSERT_NEAR(-1.546174698676721E+06, sv.position.y, 3e3);
    ASSERT_NEAR(2.521950157430313E+06, sv.position.z, 3e3);

    ASSERT_NEAR(-8.078523150700097E+02, sv.velocity.x, 0.2);
    ASSERT_NEAR(-5.477647950892673E+03, sv.velocity.y, 1.2);
    ASSERT_NEAR(-5.297615757935174E+03, sv.velocity.z, 1.1);
    ASSERT_EQ(663724800.00001490, sv.epoch);
    ASSERT_EQ(399, sv.centerOfMotionId);
    ASSERT_STREQ(IO::Astrodynamics::Frames::InertialFrames::ICRF().ToCharArray(), sv.inertialFrame);
}


TEST(API, ConvertEquinoctialElementsToStateVector)
{
    //keplerian elements
    double p = 1.0e7;
    double ecc = 0.1;
    double a = p / (1. - ecc);
    double argp = 30.0 * IO::Astrodynamics::Constants::DEG_RAD;
    double node = 15.0 * IO::Astrodynamics::Constants::DEG_RAD;
    double inc = 10.0 * IO::Astrodynamics::Constants::DEG_RAD;
    double m0 = 45.0 * IO::Astrodynamics::Constants::DEG_RAD;
    IO::Astrodynamics::Time::TDB t0{-100000000.0s};

    //equinoctial elements
    double h = ecc * sin(argp + node);
    double k = ecc * cos(argp + node);
    double p2 = tan(inc / 2.) * sin(node);
    double q = tan(inc / 2.) * cos(node);
    double L = m0 + argp + node;

    IO::Astrodynamics::API::DTO::EquinoctialElementsDTO eqDTO;
    eqDTO.SetFrame(IO::Astrodynamics::Frames::InertialFrames::ICRF().ToCharArray());
    eqDTO.declinationOfThePole = IO::Astrodynamics::Constants::PI2;
    eqDTO.rightAscensionOfThePole = -IO::Astrodynamics::Constants::PI2;
    eqDTO.ascendingNodeLongitudeRate = 0.0;
    eqDTO.periapsisLongitudeRate = 0.0;
    eqDTO.h = h;
    eqDTO.p = p2;
    eqDTO.semiMajorAxis = a;
    eqDTO.epoch = t0.GetSecondsFromJ2000().count();
    eqDTO.centerOfMotionId = 399;
    eqDTO.L = L;
    eqDTO.k = k;
    eqDTO.q = q;

    auto sv = ConvertEquinoctialElementsToStateVectorProxy(eqDTO);

    ASSERT_DOUBLE_EQ(-1557343.2179623565, sv.position.x);
    ASSERT_DOUBLE_EQ(10112046.56492505, sv.position.y);
    ASSERT_DOUBLE_EQ(1793343.6111546031, sv.position.z);
    ASSERT_DOUBLE_EQ(-6369.0795341145204, sv.velocity.x);
    ASSERT_DOUBLE_EQ(-517.51239201161684, sv.velocity.y);
    ASSERT_DOUBLE_EQ(202.52220483204573, sv.velocity.z);
    ASSERT_EQ(399, sv.centerOfMotionId);
    ASSERT_STREQ(IO::Astrodynamics::Frames::InertialFrames::ICRF().ToCharArray(), sv.inertialFrame);
}

TEST(API, ConvertEllipticStateToConic)
{
    auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    IO::Astrodynamics::API::DTO::StateVectorDTO stateVector;
    stateVector.epoch = 2451545.0; // J2000 epoch
    stateVector.position = {6800000.0, 0.0, 0.0};
    stateVector.velocity = {0.0, 8000.0, 0.0};
    stateVector.centerOfMotionId = earth->GetId();
    stateVector.SetFrame("J2000");

    auto result = ConvertStateVectorToConicOrbitalElementProxy(stateVector, earth->GetMu());

    auto stateVector2 = ConvertConicElementsToStateVectorAtEpochProxy(result, stateVector.epoch, earth->GetMu());
    EXPECT_NEAR(stateVector.position.x, stateVector2.position.x, 1e-6);
    EXPECT_NEAR(stateVector.position.y, stateVector2.position.y, 1e-6);
    EXPECT_NEAR(stateVector.position.z, stateVector2.position.z, 1e-6);
    EXPECT_NEAR(stateVector.velocity.x, stateVector2.velocity.x, 1e-6);
    EXPECT_NEAR(stateVector.velocity.y, stateVector2.velocity.y, 1e-6);
    EXPECT_NEAR(stateVector.velocity.z, stateVector2.velocity.z, 1e-6);
    EXPECT_NEAR(stateVector.epoch, stateVector2.epoch, 1e-6);
}

TEST(API, ConvertHyperbolicStateToConic)
{
    auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    IO::Astrodynamics::API::DTO::StateVectorDTO stateVector;
    stateVector.epoch = 2451545.0; // J2000 epoch
    stateVector.position = {6800000.0, 0.0, 0.0};
    stateVector.velocity = {0.0, 12000.0, 0.0};
    stateVector.centerOfMotionId = earth->GetId();
    stateVector.SetFrame("J2000");
    // double mu = 398600.4418; // Earth's gravitational parameter

    auto result = ConvertStateVectorToConicOrbitalElementProxy(stateVector, earth->GetMu());
    result.centerOfMotionId = 399;
    result.SetFrame("J2000");


    auto stateVector2 = ConvertConicElementsToStateVectorAtEpochProxy(result, stateVector.epoch, earth->GetMu());
    EXPECT_NEAR(stateVector.position.x, stateVector2.position.x, 1e-6);
    EXPECT_NEAR(stateVector.position.y, stateVector2.position.y, 1e-6);
    EXPECT_NEAR(stateVector.position.z, stateVector2.position.z, 1e-6);
    EXPECT_NEAR(stateVector.velocity.x, stateVector2.velocity.x, 1e-6);
    EXPECT_NEAR(stateVector.velocity.y, stateVector2.velocity.y, 1e-6);
    EXPECT_NEAR(stateVector.velocity.z, stateVector2.velocity.z, 1e-6);
    EXPECT_NEAR(stateVector.epoch, stateVector2.epoch, 1e-6);
}

TEST(API, GetFrameNameProxy)
{
    // SPICE's built-in frame table (Frames Required Reading, "Built-in Inertial Reference Frames" and "Built-in PCK-Based
    // IAU Body-Fixed Reference Frames"): J2000 is frame 1, ITRF93 13000 and IAU_EARTH 10013
    char name[33];
    ASSERT_TRUE(GetFrameNameProxy(1, name));
    ASSERT_STREQ("J2000", name);
    ASSERT_TRUE(GetFrameNameProxy(13000, name));
    ASSERT_STREQ("ITRF93", name);
    ASSERT_TRUE(GetFrameNameProxy(10013, name));
    ASSERT_STREQ("IAU_EARTH", name);

    // No frame of that id: false, an empty name and the message
    ASSERT_FALSE(GetFrameNameProxy(-999999000, name));
    ASSERT_STREQ("", name);
    ASSERT_STREQ("SPICE knows no frame of id -999999000", GetLastErrorProxy());
}

TEST(API, GetNaifIdProxy)
{
    // SPICE's built-in body names (NAIF IDs Required Reading, "NAIF Object ID numbers"): MOON is 301, EARTH 399, the solar
    // system barycenter 0, DSS-13 399013; bodn2c_c ignores case and compresses blanks ("Earth  Barycenter" is 3)
    int id = 0;
    ASSERT_TRUE(GetNaifIdProxy("MOON", &id)) << GetLastErrorProxy();
    ASSERT_EQ(301, id);
    ASSERT_TRUE(GetNaifIdProxy("earth", &id)) << GetLastErrorProxy();
    ASSERT_EQ(399, id);
    ASSERT_TRUE(GetNaifIdProxy("Solar System Barycenter", &id)) << GetLastErrorProxy();
    ASSERT_EQ(0, id);
    ASSERT_TRUE(GetNaifIdProxy("Earth  Barycenter", &id)) << GetLastErrorProxy();
    ASSERT_EQ(3, id);
    ASSERT_TRUE(GetNaifIdProxy("DSS-13", &id)) << GetLastErrorProxy();
    ASSERT_EQ(399013, id);

    // A name a text kernel defines (NAIF_BODY_NAME, NAIF_BODY_CODE), then none once it is unloaded
    auto file = std::filesystem::temp_directory_path() / "IOA_L8_CPP_NAME.tk";
    {
        std::ofstream out(file);
        out << "\\begindata\n   NAIF_BODY_NAME += 'IOA L8 PROBE'\n   NAIF_BODY_CODE += -999123\n\\begintext\n";
    }
    ASSERT_TRUE(LoadKernelsProxy(file.string().c_str())) << GetLastErrorProxy();
    ASSERT_TRUE(GetNaifIdProxy("ioa l8 probe", &id)) << GetLastErrorProxy();
    ASSERT_EQ(-999123, id);
    ASSERT_TRUE(UnloadKernelsProxy(file.string().c_str())) << GetLastErrorProxy();
    std::filesystem::remove(file);

    // A name SPICE does not know, the text of an identifier (bodn2c_c reads names only), a blank name and an empty one (SPICE's EMPTYSTRING): false, the
    // identifier 0 and the message, SPICE left without a pending error
    id = 42;
    ASSERT_FALSE(GetNaifIdProxy("IOA L8 PROBE", &id));
    ASSERT_EQ(0, id);
    ASSERT_STREQ("SPICE knows no body named 'IOA L8 PROBE'", GetLastErrorProxy());
    ASSERT_FALSE(GetNaifIdProxy("399", &id));
    ASSERT_STREQ("SPICE knows no body named '399'", GetLastErrorProxy());
    ASSERT_FALSE(GetNaifIdProxy("   ", &id));
    ASSERT_EQ(0, id);
    ASSERT_FALSE(GetNaifIdProxy("", &id));
    ASSERT_EQ(0, id);
    ASSERT_STREQ("SPICE(EMPTYSTRING)", GetLastErrorShortProxy());
    ASSERT_STREQ("String \"name\" has length zero.", GetLastErrorProxy());
#if !defined(_WIN32)
    // CSPICE's own symbols are not exported by the Windows DLL; the next call's success shows no pending error there too
    ASSERT_FALSE(failed_c());
#endif
    ASSERT_TRUE(GetNaifIdProxy("MOON", &id)) << GetLastErrorProxy();
    ASSERT_EQ(301, id);
}

TEST(API, GetFrameInfoProxy)
{
    // SPICE's built-in frame table (Frames Required Reading, "Built-in Inertial Reference Frames" and "Built-in PCK-Based
    // IAU Body-Fixed Reference Frames"): J2000 is the inertial frame 1 (class 1, centre the solar system barycenter),
    // IAU_EARTH the PCK frame 10013 about the Earth (class 2, centre 399); the frame kernels of the tests define MOON_ME,
    // a TK frame about the Moon (moon_080317.tf: class 4, centre 301), and DSS-13_TOPO, a TK frame about DSS-13
    // (earth_topo_201023.tf: frame 1399013, centre 399013)
    int id = -1, center = -1, frameClass = -1;
    ASSERT_TRUE(GetFrameInfoProxy("J2000", &id, &center, &frameClass)) << GetLastErrorProxy();
    ASSERT_EQ(1, id);
    ASSERT_EQ(0, center);
    ASSERT_EQ(1, frameClass);
    ASSERT_TRUE(GetFrameInfoProxy("iau_earth", &id, &center, &frameClass)) << GetLastErrorProxy();
    ASSERT_EQ(10013, id);
    ASSERT_EQ(399, center);
    ASSERT_EQ(2, frameClass);
    ASSERT_TRUE(GetFrameInfoProxy("MOON_ME", &id, &center, &frameClass)) << GetLastErrorProxy();
    ASSERT_EQ(301, center);
    ASSERT_EQ(4, frameClass);
    ASSERT_TRUE(GetFrameInfoProxy("DSS-13_TOPO", &id, &center, &frameClass)) << GetLastErrorProxy();
    ASSERT_EQ(1399013, id);
    ASSERT_EQ(399013, center);
    ASSERT_EQ(4, frameClass);

    // No frame of that name: false, zeros and the message
    ASSERT_FALSE(GetFrameInfoProxy("NO_SUCH_FRAME", &id, &center, &frameClass));
    ASSERT_EQ(0, id);
    ASSERT_EQ(0, center);
    ASSERT_EQ(0, frameClass);
    ASSERT_STREQ("SPICE knows no frame named NO_SUCH_FRAME", GetLastErrorProxy());
}

namespace
{
    // A TK frame kernel whose frame is rotated by 90 deg about z from J2000: TKFRAME_ANGLES (90, 0, 0) about the axes
    // (3, 2, 1) (NAIF, Frames Required Reading, "Defining a TK Frame Using Euler Angles")
    std::filesystem::path WriteRotatedFrameKernel(const std::string &fileName, int frameId, const std::string &frameName)
    {
        auto file = std::filesystem::temp_directory_path() / fileName;
        std::ofstream out(file);
        auto id = std::to_string(frameId);
        out << "KPL/FK\n\\begindata\n"
            << "FRAME_" << frameName << " = " << id << "\n"
            << "FRAME_" << id << "_NAME = '" << frameName << "'\n"
            << "FRAME_" << id << "_CLASS = 4\n"
            << "FRAME_" << id << "_CLASS_ID = " << id << "\n"
            << "FRAME_" << id << "_CENTER = 399\n"
            << "TKFRAME_" << id << "_RELATIVE = 'J2000'\n"
            << "TKFRAME_" << id << "_SPEC = 'ANGLES'\n"
            << "TKFRAME_" << id << "_UNITS = 'DEGREES'\n"
            << "TKFRAME_" << id << "_AXES = ( 3, 2, 1 )\n"
            << "TKFRAME_" << id << "_ANGLES = ( 90.0, 0.0, 0.0 )\n"
            << "\\begintext\n";
        return file;
    }

    // The rotation angle of the quaternion of the frame to J2000, in degrees (the sign of a quaternion is free)
    double RotationAngleDeg(const IO::Astrodynamics::API::DTO::FrameTransformationDTO &transformation)
    {
        return 2.0 * std::acos(std::min(1.0, std::abs(transformation.Rotation.w))) * 180.0 / IO::Astrodynamics::Constants::PI;
    }
}

TEST(API, UnloadKernelsProxyOfADeletedFile)
{
    // A text kernel is closed once loaded, so it can be deleted on every platform while SPICE still holds its data
    auto file = WriteRotatedFrameKernel("IOA_F02_CPP_A.tf", 1999911, "IOA_F02_CPP_A");
    ASSERT_TRUE(LoadKernelsProxy(file.string().c_str()));
    ASSERT_NEAR(90.0, RotationAngleDeg(TransformFrameProxy("IOA_F02_CPP_A", "J2000", 0.0)), 1e-10);

    std::filesystem::remove(file);
    ASSERT_TRUE(UnloadKernelsProxy(file.string().c_str()));

    // The frame is no longer known: the failed transformation is a NaN rotation with SPICE's message (#714; the zero
    // quaternion with no message before, #454)
    auto res = TransformFrameProxy("IOA_F02_CPP_A", "J2000", 0.0);
    ASSERT_TRUE(std::isnan(res.Rotation.w));
    ASSERT_TRUE(std::isnan(res.Rotation.x));
    ASSERT_TRUE(std::isnan(res.Rotation.y));
    ASSERT_TRUE(std::isnan(res.Rotation.z));
    ASSERT_NE(nullptr, std::strstr(GetLastErrorProxy(), "The frame IOA_F02_CPP_A was not recognized as a known reference frame."))
        << GetLastErrorProxy();
}

TEST(API, UnloadKernelsProxyOfANameNotLoaded)
{
    auto file = WriteRotatedFrameKernel("IOA_F02_CPP_B.tf", 1999912, "IOA_F02_CPP_B");
    ASSERT_TRUE(LoadKernelsProxy(file.string().c_str()));
    auto neverLoaded = std::filesystem::temp_directory_path() / "IOA_F02_CPP_never_loaded.tf";
    std::filesystem::remove(neverLoaded);

    // SPICE ignores a name it does not hold, and raises no error
    ASSERT_TRUE(UnloadKernelsProxy(neverLoaded.string().c_str()));
    ASSERT_NEAR(90.0, RotationAngleDeg(TransformFrameProxy("IOA_F02_CPP_B", "J2000", 0.0)), 1e-10);

    ASSERT_TRUE(UnloadKernelsProxy(file.string().c_str()));
    std::filesystem::remove(file);
}

namespace
{
    // A folder of its own under the temporary directory, emptied
    std::filesystem::path FreshFolder(const std::string &name)
    {
        auto folder = std::filesystem::temp_directory_path() / name;
        std::filesystem::remove_all(folder);
        std::filesystem::create_directories(folder);
        return folder;
    }

    // Copies of the L1 SPK of Data/SolarSystem, loaded: more DAFs in use than the 23 logical units of CSPICE's handle
    // manager, so that a later search reconnects the units it released (ZZDDHHLU)
    std::vector<std::filesystem::path> LoadSpkCopies(const std::filesystem::path &folder, int count)
    {
        std::vector<std::filesystem::path> files;
        for (int i = 0; i < count; ++i)
        {
            auto file = folder / ("x" + std::to_string(i) + ".bsp");
            std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L1_de431.bsp", file);
            EXPECT_TRUE(LoadKernelsProxy(file.string().c_str()));
            files.push_back(file);
        }
        return files;
    }

    void UnloadAll(const std::vector<std::filesystem::path> &files)
    {
        for (const auto &file: files)
        {
            UnloadKernelsProxy(file.string().c_str());
        }
    }

    void ExpectSameRotation(const IO::Astrodynamics::API::DTO::FrameTransformationDTO &expected,
                            const IO::Astrodynamics::API::DTO::FrameTransformationDTO &actual)
    {
        EXPECT_EQ(expected.Rotation.w, actual.Rotation.w);
        EXPECT_EQ(expected.Rotation.x, actual.Rotation.x);
        EXPECT_EQ(expected.Rotation.y, actual.Rotation.y);
        EXPECT_EQ(expected.Rotation.z, actual.Rotation.z);
    }
}

// KEEPER's UNLOAD opens again the other loaded kernels of the kind it unloads (unload_c -> UNLOAD -> PCKLOF). Before the
// second round of #668, a PCK deleted since its load failed that reopening (SPICE(FILENOTFOUND)) and stayed open in the DAF
// and PCK tables while KEEPER stored the handle 0 for it: no later unload or kclear_c closed it, and once its logical unit was
// released, every IAU frame failed to reconnect it (SPICE(FILEOPENFAIL), measured with CSPICE N0067). The reference is the
// IAU_EARTH rotation SPICE gives before the scenario, bit for bit
TEST(API, UnloadKernelsProxyWhenAnotherPckIsDeleted)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    const auto before = TransformFrameProxy("J2000", "IAU_EARTH", 0.0);
    ASSERT_NE(0.0, before.Rotation.w);
    auto folder = FreshFolder("ioa_g4_cpp_pck");
    auto a = folder / "a.bpc";
    auto b = folder / "b.bpc";
    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/moon_pa_de421_1900-2050.bpc", a);
    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/moon_pa_de421_1900-2050.bpc", b);
    ASSERT_TRUE(LoadKernelsProxy(a.string().c_str()));
    ASSERT_TRUE(LoadKernelsProxy(b.string().c_str()));
    std::filesystem::remove(b);

    EXPECT_TRUE(UnloadKernelsProxy(a.string().c_str()));
    auto copies = LoadSpkCopies(folder, 25);
    ExpectSameRotation(before, TransformFrameProxy("J2000", "IAU_EARTH", 0.0));
    EXPECT_TRUE(UnloadKernelsProxy(b.string().c_str()));

    UnloadAll(copies);
    std::filesystem::remove_all(folder);
    ExpectSameRotation(before, TransformFrameProxy("J2000", "IAU_EARTH", 0.0));
#endif
}

// The SPK analog, two deleted SPKs among four: whichever is unloaded first, KEEPER reopens the other one. The reference is
// the state of the Moon from the Earth SPICE gives before the scenario, bit for bit: its segments are in de440s.bsp, loaded
// before the copies, so its search passes every SPK loaded after it (SPKSFS searches the files from the last loaded)
TEST(API, UnloadKernelsProxyOfTwoDeletedSpks)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    const auto before = ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE");
    ASSERT_FALSE(std::isnan(before.position.x));
    auto folder = FreshFolder("ioa_g4_cpp_spk");
    std::vector<std::filesystem::path> files;
    for (const char *name: {"a.bsp", "b.bsp", "c.bsp", "d.bsp"})
    {
        files.push_back(folder / name);
        std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L2_de431.bsp", files.back());
        ASSERT_TRUE(LoadKernelsProxy(files.back().string().c_str()));
    }
    std::filesystem::remove(files[1]);
    std::filesystem::remove(files[2]);

    EXPECT_TRUE(UnloadKernelsProxy(files[0].string().c_str()));
    auto copies = LoadSpkCopies(folder, 25);
    const auto after = ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE");
    EXPECT_EQ(before.position.x, after.position.x);
    EXPECT_EQ(before.position.y, after.position.y);
    EXPECT_EQ(before.position.z, after.position.z);
    EXPECT_EQ(before.velocity.x, after.velocity.x);
    EXPECT_EQ(before.velocity.y, after.velocity.y);
    EXPECT_EQ(before.velocity.z, after.velocity.z);

    UnloadAll(copies);
    UnloadAll(files);
    std::filesystem::remove_all(folder);
#endif
}

#if !defined(_WIN32)
extern "C" int dafhfn_(SpiceInt *handle, char *fname, int fnameLength);

namespace
{
    // The handle KEEPER holds for a file, -1 when KEEPER does not hold it (kdata_c binds to the library's CSPICE on Linux and
    // macOS, where the shared library exports the CSPICE routines it contains)
    SpiceInt KeeperHandle(const std::filesystem::path &file)
    {
        SpiceInt count{};
        ktotal_c("ALL", &count);
        for (SpiceInt i = 0; i < count; ++i)
        {
            SpiceChar name[256]{};
            SpiceChar type[32]{};
            SpiceChar source[256]{};
            SpiceInt handle{};
            SpiceBoolean found{};
            kdata_c(i, "ALL", 256, 32, 256, name, type, source, &handle, &found);
            if (found && file.string() == name)
            {
                return handle;
            }
        }
        return -1;
    }

    // Whether a DAF handle is still open (dafhfn_ signals SPICE(NOSUCHHANDLE) for a closed one; DAF handles are not reused)
    bool DafHandleOpen(SpiceInt handle)
    {
        char name[256]{};
        dafhfn_(&handle, name, sizeof(name));
        if (failed_c())
        {
            reset_c();
            return false;
        }
        return true;
    }
}
#endif

// The native writers unload kernels too: the writer's kernel object unloads the file it writes when it is destroyed, and the
// file it replaces before writing (Kernel::~Kernel, EphemerisKernel::WriteData), and each such unload_c of an SPK opens the
// other loaded SPKs again (unload_c -> UNLOAD -> SPKLEF). Before the second round of #668, those unloads did not first
// close the deleted binary kernels: the reopening failed on a deleted SPK, which stayed open with KEEPER's handle 0,
// and the failure was left pending after the proxy returned true, so that the next unload of an SPK failed. The references
// are KEEPER's list (kdata_c) and the DAF handles (dafhfn_) of the library's CSPICE
TEST(API, WriteEphemerisProxyWhenAnotherSpkIsDeleted)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    auto folder = FreshFolder("ioa_g4_cpp_write_spk");
    auto a = folder / "a.bsp";
    auto b = folder / "b.bsp";
    auto c = folder / "c.bsp";
    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L2_de431.bsp", a);
    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L2_de431.bsp", b);
    ASSERT_TRUE(LoadKernelsProxy(a.string().c_str()));
    ASSERT_TRUE(LoadKernelsProxy(b.string().c_str()));
    const SpiceInt handle = KeeperHandle(b);
    ASSERT_GT(handle, 0);
    std::filesystem::remove(b);

    IO::Astrodynamics::API::DTO::StateVectorDTO sv[3];
    for (int i = 0; i < 3; ++i)
    {
        sv[i].position = {6800000.0 + i, 0.0, 0.0};
        sv[i].velocity = {0.0, 8000.0, 0.0};
        sv[i].epoch = i;
        sv[i].centerOfMotionId = 399;
        sv[i].SetFrame("J2000");
    }

    // Written twice: the second write replaces the file, which unloads it in WriteData
    EXPECT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999971, sv, 3));
    EXPECT_FALSE(failed_c());
    EXPECT_EQ(-1, KeeperHandle(b));
    EXPECT_FALSE(DafHandleOpen(handle));
    ASSERT_TRUE(LoadKernelsProxy(c.string().c_str()));
    EXPECT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999971, sv, 3));
    EXPECT_FALSE(failed_c());
    EXPECT_TRUE(UnloadKernelsProxy(a.string().c_str()));
    EXPECT_TRUE(UnloadKernelsProxy(c.string().c_str()));
    EXPECT_EQ(-1, KeeperHandle(a));
    EXPECT_EQ(-1, KeeperHandle(c));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// The CK analog: the writer's kernel object unloads the CK it writes when it is destroyed, which opens the other loaded CKs
// again (unload_c -> UNLOAD -> CKLPF). Two CKs of the spacecraft -175 written by the proxy itself, loaded, the second deleted
TEST(API, WriteOrientationProxyWhenAnotherCkIsDeleted)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbitalParams = std::make_unique<
        IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                           IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                           IO::Astrodynamics::Time::TDB(0.0s),
                                                           IO::Astrodynamics::Frames::InertialFrames::ICRF());
    IO::Astrodynamics::Body::Spacecraft::Spacecraft spc(-175, "SPC000", 1000.0, 3000.0, std::string(SpacecraftPath),
                                                        std::move(orbitalParams));
    IO::Astrodynamics::API::DTO::StateOrientationDTO so[3];
    for (int i = 0; i < 3; ++i)
    {
        so[i].orientation = {1.0, 0.0, 0.0, 0.0};
        so[i].angularVelocity = {0.0, 0.0, 0.0};
        so[i].epoch = i;
        so[i].SetFrame("J2000");
    }

    auto folder = FreshFolder("ioa_g4_cpp_write_ck");
    auto a = folder / "a.bc";
    auto b = folder / "b.bc";
    auto c = folder / "c.bc";
    ASSERT_TRUE(WriteOrientationProxy(a.string().c_str(), -175, so, 3));
    ASSERT_TRUE(WriteOrientationProxy(b.string().c_str(), -175, so, 3));
    ASSERT_TRUE(LoadKernelsProxy(a.string().c_str()));
    ASSERT_TRUE(LoadKernelsProxy(b.string().c_str()));
    const SpiceInt handle = KeeperHandle(b);
    ASSERT_GT(handle, 0);
    std::filesystem::remove(b);

    EXPECT_TRUE(WriteOrientationProxy(c.string().c_str(), -175, so, 3));
    EXPECT_FALSE(failed_c());
    EXPECT_EQ(-1, KeeperHandle(b));
    EXPECT_FALSE(DafHandleOpen(handle));
    EXPECT_TRUE(UnloadKernelsProxy(a.string().c_str()));
    EXPECT_EQ(-1, KeeperHandle(a));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// A meta-kernel that names its SPK relative to the working directory of its load: SPICE holds the SPK under that relative
// name, and once the working directory changed the name no longer reaches the file, which still exists. Tested by that
// name, the next load of any kernel would take it for deleted, close it and unload it (the first version of the cleanup of
// the second round of #668 did). A relative name is left to SPICE: KEEPER keeps the SPK with its handle open. The references are KEEPER's list and the DAF handles
TEST(API, LoadKernelsProxyAfterTheWorkingDirectoryChangedKeepsAnSpkAMetaKernelNamesRelatively)
{
#if defined(_WIN32)
    GTEST_SKIP() << "KEEPER's list is read through the CSPICE routines the shared library exports on Linux and macOS only";
#else
    auto folder = FreshFolder("ioa_g4_cpp_relative");
    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L2_de431.bsp", folder / "x.bsp");
    {
        std::ofstream metaKernel(folder / "mk.tm");
        metaKernel << "KPL/MK\n\\begindata\nKERNELS_TO_LOAD = ( 'x.bsp' )\n\\begintext\n";
        std::ofstream text(folder / "t.tk");
        text << "KPL/PCK\n\\begindata\nIOA_G4_RELATIVE = 1\n\\begintext\n";
    }
    const auto workingDirectory = std::filesystem::current_path();
    std::filesystem::current_path(folder);
    const bool loaded = LoadKernelsProxy((folder / "mk.tm").string().c_str());
    std::filesystem::current_path(workingDirectory);
    ASSERT_TRUE(loaded);
    const SpiceInt handle = KeeperHandle("x.bsp");
    ASSERT_GT(handle, 0);

    EXPECT_TRUE(LoadKernelsProxy((folder / "t.tk").string().c_str()));
    EXPECT_EQ(handle, KeeperHandle("x.bsp"));
    EXPECT_TRUE(DafHandleOpen(handle));

    EXPECT_TRUE(UnloadKernelsProxy((folder / "t.tk").string().c_str()));
    EXPECT_TRUE(UnloadKernelsProxy((folder / "mk.tm").string().c_str()));
    EXPECT_EQ(-1, KeeperHandle("x.bsp"));
    EXPECT_FALSE(DafHandleOpen(handle));
    std::filesystem::remove_all(folder);
#endif
}

// A direct C++ caller that loads an SPK by a name relative to the working directory: SPICE holds it under that name, and once
// the working directory changed the name no longer tells whether the file was deleted. The native drop of the deleted binary
// kernels tests only the names SPICE holds as absolute paths, so it leaves this one to SPICE, as it does a meta-kernel's
// relative names (fourth round of #668). The references are KEEPER's list (kdata_c) and the DAF handles (dafhfn_)
TEST(API, LoadKernelsProxyAfterTheWorkingDirectoryChangedKeepsAnSpkLoadedByARelativeName)
{
#if defined(_WIN32)
    GTEST_SKIP() << "KEEPER's list is read through the CSPICE routines the shared library exports on Linux and macOS only";
#else
    auto folder = FreshFolder("ioa_j1_cpp_relative_direct");
    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L2_de431.bsp", folder / "y.bsp");
    {
        std::ofstream text(folder / "t.tk");
        text << "KPL/PCK\n\\begindata\nIOA_J1_RELATIVE = 1\n\\begintext\n";
    }
    // The working directory is restored before any other kernel call: the harness loads Data/SolarSystem by relative names,
    // which KEEPER opens again by those names
    const auto workingDirectory = std::filesystem::current_path();
    std::filesystem::current_path(folder);
    const bool loaded = LoadKernelsProxy("y.bsp");
    std::filesystem::current_path(workingDirectory);
    ASSERT_TRUE(loaded);
    const SpiceInt handle = KeeperHandle("y.bsp");
    ASSERT_GT(handle, 0);

    EXPECT_TRUE(LoadKernelsProxy((folder / "t.tk").string().c_str()));
    EXPECT_EQ(handle, KeeperHandle("y.bsp"));
    EXPECT_TRUE(DafHandleOpen(handle));

    EXPECT_TRUE(UnloadKernelsProxy((folder / "t.tk").string().c_str()));
    EXPECT_TRUE(UnloadKernelsProxy("y.bsp"));
    EXPECT_EQ(-1, KeeperHandle("y.bsp"));
    EXPECT_FALSE(DafHandleOpen(handle));
    std::filesystem::remove_all(folder);
#endif
}

#if !defined(_WIN32)
namespace
{
    // Loads the meta-kernel mk.tm of the folder, which names the file relatively, with the working directory set to the
    // folder, restored at once (the harness loads Data/SolarSystem by relative names, which KEEPER opens again by those names)
    bool LoadRelativeMetaKernel(const std::filesystem::path &folder, const std::string &name)
    {
        {
            std::ofstream metaKernel(folder / "mk.tm");
            metaKernel << "KPL/MK\n\\begindata\nKERNELS_TO_LOAD = ( '" << name << "' )\n\\begintext\n";
        }
        const auto workingDirectory = std::filesystem::current_path();
        std::filesystem::current_path(folder);
        const bool loaded = LoadKernelsProxy((folder / "mk.tm").string().c_str());
        std::filesystem::current_path(workingDirectory);
        return loaded;
    }

    void ExpectSameState(const IO::Astrodynamics::API::DTO::StateVectorDTO &expected,
                         const IO::Astrodynamics::API::DTO::StateVectorDTO &actual)
    {
        EXPECT_EQ(expected.position.x, actual.position.x);
        EXPECT_EQ(expected.position.y, actual.position.y);
        EXPECT_EQ(expected.position.z, actual.position.z);
        EXPECT_EQ(expected.velocity.x, actual.velocity.x);
        EXPECT_EQ(expected.velocity.y, actual.velocity.y);
        EXPECT_EQ(expected.velocity.z, actual.velocity.z);
    }
}
#endif

// The writer's kernel object unloads the SPK it wrote when it is destroyed (Kernel::~Kernel), which opens the other loaded
// SPKs again (unload_c -> UNLOAD -> SPKLEF -> DAFOPR). An SPK SPICE holds under a relative name is left to KEEPER by the
// native drop of the deleted kernels, so once its file is deleted that reopening fails (SPICE(FILENOTFOUND)). Before the
// fourth round of #668 the failure came after the proxy's last check: the proxy returned true and left it pending, and the
// next proxy, an unrelated read, failed with it (a NaN state). The proxy now reports it and leaves nothing pending. The
// reference is the state of the Moon from the Earth SPICE gives before the scenario, bit for bit, and failed_c
TEST(API, WriteEphemerisProxyWhenAnSpkHeldUnderARelativeNameIsDeleted)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    const auto before = ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE");
    ASSERT_FALSE(std::isnan(before.position.x));
    auto folder = FreshFolder("ioa_j1_cpp_write_relative_spk");
    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L2_de431.bsp", folder / "x.bsp");
    ASSERT_TRUE(LoadRelativeMetaKernel(folder, "x.bsp"));
    const SpiceInt handle = KeeperHandle("x.bsp");
    ASSERT_GT(handle, 0);
    std::filesystem::remove(folder / "x.bsp");

    IO::Astrodynamics::API::DTO::StateVectorDTO sv[3];
    for (int i = 0; i < 3; ++i)
    {
        sv[i].position = {6800000.0 + i, 0.0, 0.0};
        sv[i].velocity = {0.0, 8000.0, 0.0};
        sv[i].epoch = i;
        sv[i].centerOfMotionId = 399;
        sv[i].SetFrame("J2000");
    }

    const bool written = WriteEphemerisProxy((folder / "c.bsp").string().c_str(), -1999981, sv, 3);
    const bool pending = failed_c();
    const std::string message = GetLastErrorProxy();
    reset_c();
    EXPECT_FALSE(written);
    EXPECT_FALSE(pending);
    EXPECT_NE(std::string::npos, message.find("x.bsp")) << message;
    ExpectSameState(before, ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE"));

    // The orphan, still open under the handle the failed reopening left, is closed by that handle
    spkuef_c(handle);
    EXPECT_TRUE(UnloadKernelsProxy((folder / "mk.tm").string().c_str()));
    reset_c();
    ExpectSameState(before, ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE"));
    std::filesystem::remove_all(folder);
#endif
}

// The CK analog: the writer's kernel object unloads the CK it wrote when it is destroyed, which opens the other loaded CKs
// again (unload_c -> UNLOAD -> CKLPF -> DAFOPR), and fails on a deleted CK SPICE holds under a relative name
TEST(API, WriteOrientationProxyWhenACkHeldUnderARelativeNameIsDeleted)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbitalParams = std::make_unique<
        IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                           IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                           IO::Astrodynamics::Time::TDB(0.0s),
                                                           IO::Astrodynamics::Frames::InertialFrames::ICRF());
    IO::Astrodynamics::Body::Spacecraft::Spacecraft spc(-175, "SPC000", 1000.0, 3000.0, std::string(SpacecraftPath),
                                                        std::move(orbitalParams));
    IO::Astrodynamics::API::DTO::StateOrientationDTO so[3];
    for (int i = 0; i < 3; ++i)
    {
        so[i].orientation = {1.0, 0.0, 0.0, 0.0};
        so[i].angularVelocity = {0.0, 0.0, 0.0};
        so[i].epoch = i;
        so[i].SetFrame("J2000");
    }

    const auto before = ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE");
    ASSERT_FALSE(std::isnan(before.position.x));
    auto folder = FreshFolder("ioa_j1_cpp_write_relative_ck");
    ASSERT_TRUE(WriteOrientationProxy((folder / "x.bc").string().c_str(), -175, so, 3));
    ASSERT_TRUE(LoadRelativeMetaKernel(folder, "x.bc"));
    const SpiceInt handle = KeeperHandle("x.bc");
    ASSERT_GT(handle, 0);
    std::filesystem::remove(folder / "x.bc");

    const bool written = WriteOrientationProxy((folder / "c.bc").string().c_str(), -175, so, 3);
    const bool pending = failed_c();
    const std::string message = GetLastErrorProxy();
    reset_c();
    EXPECT_FALSE(written);
    EXPECT_FALSE(pending);
    EXPECT_NE(std::string::npos, message.find("x.bc")) << message;
    ExpectSameState(before, ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE"));

    ckupf_c(handle);
    EXPECT_TRUE(UnloadKernelsProxy((folder / "mk.tm").string().c_str()));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

#if !defined(_WIN32)
namespace
{
    std::string FileBytes(const std::filesystem::path &file)
    {
        std::ifstream stream(file, std::ios::binary);
        return {std::istreambuf_iterator<char>(stream), std::istreambuf_iterator<char>()};
    }
}
#endif

// The writer replaces an existing SPK: its kernel object loads that file, and WriteData unloads it before removing it. That
// unload opens the other loaded SPKs again (unload_c -> UNLOAD -> SPKLEF -> DAFOPR) and fails on a deleted SPK SPICE holds
// under a relative name. Before the review of the fourth round of #668 the writer went on: it removed the file, spkopn_c
// returned at once on the pending error, and the call failed with the old file gone and no new one written. The writer now
// stops before the removal: the old file is left on disk as it was, unloaded (KEEPER's unload closed it before reopening the
// others), and the failure is reported, nothing pending. References: the file's own bytes before the call, KEEPER's list
// (kdata_c), failed_c, and the Moon state SPICE gives before the scenario, bit for bit
TEST(API, WriteEphemerisProxyReplacingAFileWhenAnSpkHeldUnderARelativeNameIsDeleted)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    const auto before = ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE");
    ASSERT_FALSE(std::isnan(before.position.x));
    auto folder = FreshFolder("ioa_j1_cpp_replace_relative_spk");
    IO::Astrodynamics::API::DTO::StateVectorDTO sv[3];
    for (int i = 0; i < 3; ++i)
    {
        sv[i].position = {6800000.0 + i, 0.0, 0.0};
        sv[i].velocity = {0.0, 8000.0, 0.0};
        sv[i].epoch = i;
        sv[i].centerOfMotionId = 399;
        sv[i].SetFrame("J2000");
    }
    const auto c = folder / "c.bsp";
    ASSERT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999982, sv, 3));
    const std::string written = FileBytes(c);
    ASSERT_FALSE(written.empty());

    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L2_de431.bsp", folder / "x.bsp");
    ASSERT_TRUE(LoadRelativeMetaKernel(folder, "x.bsp"));
    const SpiceInt handle = KeeperHandle("x.bsp");
    ASSERT_GT(handle, 0);
    std::filesystem::remove(folder / "x.bsp");

    sv[0].position.x = 6900000.0;
    const bool replaced = WriteEphemerisProxy(c.string().c_str(), -1999982, sv, 3);
    const bool pending = failed_c();
    const std::string message = GetLastErrorProxy();
    reset_c();
    EXPECT_FALSE(replaced);
    EXPECT_FALSE(pending);
    EXPECT_NE(std::string::npos, message.find("x.bsp")) << message;
    ASSERT_TRUE(std::filesystem::exists(c));
    EXPECT_EQ(written, FileBytes(c));
    EXPECT_EQ(-1, KeeperHandle(c));
    ExpectSameState(before, ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE"));

    spkuef_c(handle);
    EXPECT_TRUE(UnloadKernelsProxy((folder / "mk.tm").string().c_str()));
    reset_c();
    ExpectSameState(before, ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE"));
    std::filesystem::remove_all(folder);
#endif
}

// The CK analog: WriteOrientations unloads the CK it replaces (unload_c -> UNLOAD -> CKLPF) before removing it, and that
// unload fails on a deleted CK SPICE holds under a relative name; the old CK is left on disk as it was
TEST(API, WriteOrientationProxyReplacingAFileWhenACkHeldUnderARelativeNameIsDeleted)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbitalParams = std::make_unique<
        IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                           IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                           IO::Astrodynamics::Time::TDB(0.0s),
                                                           IO::Astrodynamics::Frames::InertialFrames::ICRF());
    IO::Astrodynamics::Body::Spacecraft::Spacecraft spc(-175, "SPC000", 1000.0, 3000.0, std::string(SpacecraftPath),
                                                        std::move(orbitalParams));
    IO::Astrodynamics::API::DTO::StateOrientationDTO so[3];
    for (int i = 0; i < 3; ++i)
    {
        so[i].orientation = {1.0, 0.0, 0.0, 0.0};
        so[i].angularVelocity = {0.0, 0.0, 0.0};
        so[i].epoch = i;
        so[i].SetFrame("J2000");
    }

    const auto before = ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE");
    ASSERT_FALSE(std::isnan(before.position.x));
    auto folder = FreshFolder("ioa_j1_cpp_replace_relative_ck");
    const auto c = folder / "c.bc";
    ASSERT_TRUE(WriteOrientationProxy(c.string().c_str(), -175, so, 3));
    const std::string written = FileBytes(c);
    ASSERT_FALSE(written.empty());
    ASSERT_TRUE(WriteOrientationProxy((folder / "x.bc").string().c_str(), -175, so, 3));
    ASSERT_TRUE(LoadRelativeMetaKernel(folder, "x.bc"));
    const SpiceInt handle = KeeperHandle("x.bc");
    ASSERT_GT(handle, 0);
    std::filesystem::remove(folder / "x.bc");

    so[0].orientation = {0.0, 1.0, 0.0, 0.0};
    const bool replaced = WriteOrientationProxy(c.string().c_str(), -175, so, 3);
    const bool pending = failed_c();
    const std::string message = GetLastErrorProxy();
    reset_c();
    EXPECT_FALSE(replaced);
    EXPECT_FALSE(pending);
    EXPECT_NE(std::string::npos, message.find("x.bc")) << message;
    ASSERT_TRUE(std::filesystem::exists(c));
    EXPECT_EQ(written, FileBytes(c));
    EXPECT_EQ(-1, KeeperHandle(c));
    ExpectSameState(before, ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE"));

    ckupf_c(handle);
    EXPECT_TRUE(UnloadKernelsProxy((folder / "mk.tm").string().c_str()));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// #706: the native writers and the kernel loaders let a C++ exception cross P/Invoke, which ended the host process
// (std::terminate, exit code 134). The rule of the native writer itself is the reference (EphemerisKernel::WriteData: three
// states or more, in one frame), with POSIX's ELOOP for a symbolic-link loop, and KEEPER's list (kdata_c) for the kernels a
// writer leaves loaded
namespace
{
    // Equally spaced states of a circular orbit about the Earth in J2000, from the epoch, x offset by dx
    std::vector<IO::Astrodynamics::API::DTO::StateVectorDTO> EarthStates(int count, double dx = 0.0)
    {
        std::vector<IO::Astrodynamics::API::DTO::StateVectorDTO> sv(count);
        for (int i = 0; i < count; ++i)
        {
            sv[i].position = {6800000.0 + dx + i, 0.0, 0.0};
            sv[i].velocity = {0.0, 8000.0, 0.0};
            sv[i].epoch = i;
            sv[i].centerOfMotionId = 399;
            sv[i].SetFrame("J2000");
        }
        return sv;
    }

#if !defined(_WIN32)
    // Whether SPICE has an error pending, which is then reset (failed_c and reset_c bind to the library's CSPICE on Linux and
    // macOS, where the shared library exports the CSPICE routines it contains)
    bool TakePendingSpiceError()
    {
        const bool pending = failed_c();
        reset_c();
        return pending;
    }
#else
    // The Windows DLL exports no CSPICE routine, so the pending error is checked on Linux and macOS only; the proxy's result,
    // its message and the file are checked on every platform
    bool TakePendingSpiceError()
    {
        return false;
    }
#endif

    // Calls the writer of an SPK and expects it to return false without an exception, nothing pending, nothing written, and
    // the message to contain the given text
    void ExpectEphemerisRejected(std::vector<IO::Astrodynamics::API::DTO::StateVectorDTO> sv, const std::string &name,
                                 const std::string &text)
    {
        auto folder = FreshFolder(name);
        const auto file = folder / "e.bsp";
        bool written = true;
        EXPECT_NO_THROW(written = WriteEphemerisProxy(file.string().c_str(), -1999701, sv.data(),
                                                      static_cast<unsigned int>(sv.size())));
        const std::string message = GetLastErrorProxy();
        const bool pending = TakePendingSpiceError();
        EXPECT_FALSE(written);
        EXPECT_FALSE(pending);
        EXPECT_NE(std::string::npos, message.find(text)) << message;
        EXPECT_FALSE(std::filesystem::exists(file));
        std::filesystem::remove_all(folder);
    }

    std::vector<IO::Astrodynamics::API::DTO::StateOrientationDTO> Records(int count)
    {
        std::vector<IO::Astrodynamics::API::DTO::StateOrientationDTO> so(std::max(count, 1));
        for (int i = 0; i < count; ++i)
        {
            so[i].orientation = {1.0, 0.0, 0.0, 0.0};
            so[i].angularVelocity = {0.0, 0.0, 0.0};
            so[i].epoch = i;
            so[i].SetFrame("J2000");
        }
        return so;
    }

    void ExpectOrientationRejected(std::vector<IO::Astrodynamics::API::DTO::StateOrientationDTO> so, unsigned int size,
                                   const std::string &name, const std::string &text)
    {
        auto folder = FreshFolder(name);
        const auto file = folder / "o.bc";
        bool written = true;
        EXPECT_NO_THROW(written = WriteOrientationProxy(file.string().c_str(), -175, so.data(), size));
        const std::string message = GetLastErrorProxy();
        const bool pending = TakePendingSpiceError();
        EXPECT_FALSE(written);
        EXPECT_FALSE(pending);
        EXPECT_NE(std::string::npos, message.find(text)) << message;
        EXPECT_FALSE(std::filesystem::exists(file));
        std::filesystem::remove_all(folder);
    }
}

TEST(API, WriteEphemerisProxyOfOneStateReturnsFalse)
{
    ExpectEphemerisRejected(EarthStates(1), "ioa_k1_cpp_one_state", "State vector set must have 3 items or more");
}

TEST(API, WriteEphemerisProxyOfTwoStatesReturnsFalse)
{
    ExpectEphemerisRejected(EarthStates(2), "ioa_k1_cpp_two_states", "State vector set must have 3 items or more");
}

TEST(API, WriteEphemerisProxyOfTwoFramesReturnsFalse)
{
    auto sv = EarthStates(3);
    sv[2].SetFrame("ECLIPJ2000");
    ExpectEphemerisRejected(sv, "ioa_k1_cpp_two_frames", "State vectors must have the same frame");
}

TEST(API, WriteOrientationProxyOfNoRecordReturnsFalse)
{
    ExpectOrientationRejected(Records(0), 0, "ioa_k1_cpp_no_record", "Orientation array is empty");
}

TEST(API, WriteOrientationProxyOfTwoFramesReturnsFalse)
{
    auto so = Records(3);
    so[2].SetFrame("ECLIPJ2000");
    ExpectOrientationRejected(so, 3, "ioa_k1_cpp_two_frames_ck", "All orientations must have the same frame");
}

// A path that is a loop of symbolic links: the throwing std::filesystem calls of the kernel objects (exists) and of
// KernelsLoader (is_regular_file) raise filesystem_error with POSIX's ELOOP, which crossed P/Invoke. Each proxy now returns
// false with the message, nothing pending, nothing loaded; the unload, which tests the path without throwing, still succeeds
TEST(API, KernelProxiesOfASymbolicLinkLoopReturnFalse)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A symbolic link needs a privilege on Windows";
#else
    auto folder = FreshFolder("ioa_k1_cpp_loop");
    const auto a = folder / "a.bsp";
    const auto b = folder / "b.bsp";
    std::filesystem::create_symlink(b, a);
    std::filesystem::create_symlink(a, b);
    auto sv = EarthStates(3);
    auto so = Records(3);

    const auto expectRejected = [&](const std::function<bool()> &call, const char *what)
    {
        bool result = true;
        EXPECT_NO_THROW(result = call()) << what;
        const bool pending = failed_c();
        const std::string message = GetLastErrorProxy();
        reset_c();
        EXPECT_FALSE(result) << what;
        EXPECT_FALSE(pending) << what;
        EXPECT_NE(std::string::npos, message.find("symbolic links")) << what << ": " << message;
        EXPECT_EQ(-1, KeeperHandle(a)) << what;
    };
    expectRejected([&] { return WriteEphemerisProxy(a.string().c_str(), -1999702, sv.data(), 3); }, "WriteEphemerisProxy");
    expectRejected([&] { return WriteOrientationProxy(a.string().c_str(), -175, so.data(), 3); }, "WriteOrientationProxy");
    expectRejected([&] { return LoadKernelsProxy(a.string().c_str()); }, "LoadKernelsProxy");
    EXPECT_TRUE(UnloadKernelsProxy(a.string().c_str()));
    EXPECT_FALSE(failed_c());
    std::filesystem::remove_all(folder);
#endif
}

// A file the writer replaces, loaded twice before: furnsh_c of a file already loaded adds a second entry of the same handle
// to KEEPER, and each unload_c removes one. The writer's kernel object loads it once more, then WriteData unloaded it once:
// the loads before were left in KEEPER, which went on holding the replaced file, deleted but open, and reading its data
// (measured on c533a6e). The writer now unloads every load of the name, so the written file is no longer loaded and, loaded
// again, gives the new states. References: KEEPER's list (kdata_c) and the states written
TEST(API, WriteEphemerisProxyReplacingAFileLoadedTwiceUnloadsEveryLoad)
{
#if defined(_WIN32)
    GTEST_SKIP() << "KEEPER's list is read through the CSPICE routines the shared library exports on Linux and macOS only";
#else
    auto folder = FreshFolder("ioa_k1_cpp_loaded_twice");
    const auto c = folder / "c.bsp";
    auto first = EarthStates(3);
    ASSERT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999703, first.data(), 3));
    furnsh_c(c.string().c_str());
    furnsh_c(c.string().c_str());
    ASSERT_FALSE(failed_c());
    ASSERT_GT(KeeperHandle(c), 0);

    auto second = EarthStates(5, 5000.0);
    EXPECT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999703, second.data(), 5));
    EXPECT_FALSE(failed_c());
    EXPECT_EQ(-1, KeeperHandle(c));

    ASSERT_TRUE(LoadKernelsProxy(c.string().c_str()));
    const auto read = ReadEphemerisAtGivenEpochProxy(4.0, 399, -1999703, "J2000", "NONE");
    EXPECT_DOUBLE_EQ(second[4].position.x, read.position.x);
    for (int i = 0; i < 4 && KeeperHandle(c) != -1; ++i)
    {
        UnloadKernelsProxy(c.string().c_str());
    }
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// The CK analog: OrientationKernel::WriteOrientations unloads every load of the CK it replaces
TEST(API, WriteOrientationProxyReplacingAFileLoadedTwiceUnloadsEveryLoad)
{
#if defined(_WIN32)
    GTEST_SKIP() << "KEEPER's list is read through the CSPICE routines the shared library exports on Linux and macOS only";
#else
    const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbitalParams = std::make_unique<
        IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                           IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                           IO::Astrodynamics::Time::TDB(0.0s),
                                                           IO::Astrodynamics::Frames::InertialFrames::ICRF());
    IO::Astrodynamics::Body::Spacecraft::Spacecraft spc(-175, "SPC000", 1000.0, 3000.0, std::string(SpacecraftPath),
                                                        std::move(orbitalParams));
    auto folder = FreshFolder("ioa_k1_cpp_ck_loaded_twice");
    const auto c = folder / "c.bc";
    auto so = Records(3);
    ASSERT_TRUE(WriteOrientationProxy(c.string().c_str(), -175, so.data(), 3));
    furnsh_c(c.string().c_str());
    furnsh_c(c.string().c_str());
    ASSERT_FALSE(failed_c());
    ASSERT_GT(KeeperHandle(c), 0);

    auto more = Records(5);
    EXPECT_TRUE(WriteOrientationProxy(c.string().c_str(), -175, more.data(), 5));
    EXPECT_FALSE(failed_c());
    EXPECT_EQ(-1, KeeperHandle(c));
    for (int i = 0; i < 4 && KeeperHandle(c) != -1; ++i)
    {
        UnloadKernelsProxy(c.string().c_str());
    }
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// UnloadKernelsProxy dropped SPICE's message of a failed unload: it reset SPICE without copying the message to lastError, so
// the .NET layer could not name the cause. The unload of an SPK opens the other loaded SPKs again (unload_c -> UNLOAD ->
// SPKLEF) and fails on a deleted SPK SPICE holds under a relative name (SPICE(FILENOTFOUND)). Reference: that message, which
// names the deleted file
TEST(API, UnloadKernelsProxyKeepsTheMessageOfAFailedUnload)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A loaded binary kernel cannot be deleted on Windows";
#else
    const auto before = ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE");
    ASSERT_FALSE(std::isnan(before.position.x));
    auto folder = FreshFolder("ioa_k1_cpp_unload_message");
    const auto c = folder / "c.bsp";
    auto sv = EarthStates(3);
    ASSERT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999704, sv.data(), 3));
    ASSERT_TRUE(LoadKernelsProxy(c.string().c_str()));
    std::filesystem::copy_file(std::string(SolarSystemKernelPath) + "/L2_de431.bsp", folder / "x.bsp");
    ASSERT_TRUE(LoadRelativeMetaKernel(folder, "x.bsp"));
    const SpiceInt handle = KeeperHandle("x.bsp");
    ASSERT_GT(handle, 0);
    std::filesystem::remove(folder / "x.bsp");

    const bool unloaded = UnloadKernelsProxy(c.string().c_str());
    const bool pending = failed_c();
    const std::string message = GetLastErrorProxy();
    reset_c();
    EXPECT_FALSE(unloaded);
    EXPECT_FALSE(pending);
    EXPECT_NE(std::string::npos, message.find("x.bsp")) << message;

    spkuef_c(handle);
    EXPECT_TRUE(UnloadKernelsProxy((folder / "mk.tm").string().c_str()));
    reset_c();
    ExpectSameState(before, ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE"));
    std::filesystem::remove_all(folder);
#endif
}

// A file the writer replaces, loaded under the name of a symbolic link to it, and of a link to that link: KEEPER held the
// replaced file through each name, deleted but open, and SPICE went on reading its data once the link named the new file
// (review of #706, measured on 9338a40: KEEPER still held both links). The writer now unloads every name whose symbolic
// links resolve through the file it replaces. References: KEEPER's list (kdata_c) and the states written
TEST(API, WriteEphemerisProxyReplacingAFileLoadedThroughSymbolicLinksUnloadsThem)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A symbolic link needs a privilege on Windows";
#else
    auto folder = FreshFolder("ioa_k1r_cpp_link_spk");
    const auto c = folder / "c.bsp";
    const auto link = folder / "link.bsp";
    const auto chain = folder / "chain.bsp";
    auto first = EarthStates(3);
    ASSERT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999731, first.data(), 3));
    std::filesystem::create_symlink(c, link);
    std::filesystem::create_symlink(link, chain);
    ASSERT_TRUE(LoadKernelsProxy(link.string().c_str()));
    ASSERT_TRUE(LoadKernelsProxy(chain.string().c_str()));
    ASSERT_GT(KeeperHandle(link), 0);
    ASSERT_GT(KeeperHandle(chain), 0);

    auto second = EarthStates(5, 5000.0);
    EXPECT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999731, second.data(), 5));
    EXPECT_FALSE(failed_c());
    EXPECT_EQ(-1, KeeperHandle(link));
    EXPECT_EQ(-1, KeeperHandle(chain));

    ASSERT_TRUE(LoadKernelsProxy(link.string().c_str()));
    const auto read = ReadEphemerisAtGivenEpochProxy(4.0, 399, -1999731, "J2000", "NONE");
    EXPECT_DOUBLE_EQ(second[4].position.x, read.position.x);
    EXPECT_TRUE(UnloadKernelsProxy(link.string().c_str()));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// The writer given a symbolic link replaces the link, not the file it names: the file stays loaded, its data unchanged,
// and a name that resolves through the link (a link to the link) is unloaded, since it now names the new file. A hard link
// to a replaced file still names the replaced data, which the replacement leaves on disk: it stays loaded too. References:
// KEEPER's list and the states written
TEST(API, WriteEphemerisProxyReplacingALinkKeepsTheFilesThatDoNotResolveThroughIt)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A symbolic link needs a privilege on Windows";
#else
    auto folder = FreshFolder("ioa_k1r_cpp_link_kept");
    const auto c = folder / "c.bsp";
    const auto link = folder / "link.bsp";
    const auto chain = folder / "chain.bsp";
    const auto d = folder / "d.bsp";
    const auto hard = folder / "hard.bsp";
    auto first = EarthStates(3);
    ASSERT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999732, first.data(), 3));
    ASSERT_TRUE(WriteEphemerisProxy(d.string().c_str(), -1999733, first.data(), 3));
    std::filesystem::create_symlink(c, link);
    std::filesystem::create_symlink(link, chain);
    std::filesystem::create_hard_link(d, hard);
    ASSERT_TRUE(LoadKernelsProxy(c.string().c_str()));
    ASSERT_TRUE(LoadKernelsProxy(chain.string().c_str()));
    ASSERT_TRUE(LoadKernelsProxy(hard.string().c_str()));

    auto second = EarthStates(5, 5000.0);
    EXPECT_TRUE(WriteEphemerisProxy(link.string().c_str(), -1999732, second.data(), 5));
    EXPECT_TRUE(WriteEphemerisProxy(d.string().c_str(), -1999733, second.data(), 5));
    EXPECT_FALSE(failed_c());
    EXPECT_GT(KeeperHandle(c), 0);
    EXPECT_EQ(-1, KeeperHandle(chain));
    EXPECT_GT(KeeperHandle(hard), 0);
    EXPECT_FALSE(std::filesystem::is_symlink(link));
    EXPECT_DOUBLE_EQ(first[1].position.x, ReadEphemerisAtGivenEpochProxy(1.0, 399, -1999732, "J2000", "NONE").position.x);
    EXPECT_DOUBLE_EQ(first[1].position.x, ReadEphemerisAtGivenEpochProxy(1.0, 399, -1999733, "J2000", "NONE").position.x);
    EXPECT_TRUE(UnloadKernelsProxy(c.string().c_str()));
    EXPECT_TRUE(UnloadKernelsProxy(hard.string().c_str()));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// The CK analog of WriteEphemerisProxyReplacingAFileLoadedThroughSymbolicLinksUnloadsThem
TEST(API, WriteOrientationProxyReplacingAFileLoadedThroughASymbolicLinkUnloadsIt)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A symbolic link needs a privilege on Windows";
#else
    const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbitalParams = std::make_unique<
        IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                           IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                           IO::Astrodynamics::Time::TDB(0.0s),
                                                           IO::Astrodynamics::Frames::InertialFrames::ICRF());
    IO::Astrodynamics::Body::Spacecraft::Spacecraft spc(-175, "SPC000", 1000.0, 3000.0, std::string(SpacecraftPath),
                                                        std::move(orbitalParams));
    auto folder = FreshFolder("ioa_k1r_cpp_link_ck");
    const auto c = folder / "c.bc";
    const auto link = folder / "link.bc";
    auto so = Records(3);
    ASSERT_TRUE(WriteOrientationProxy(c.string().c_str(), -175, so.data(), 3));
    std::filesystem::create_symlink(c, link);
    ASSERT_TRUE(LoadKernelsProxy(link.string().c_str()));
    ASSERT_GT(KeeperHandle(link), 0);

    auto more = Records(5);
    EXPECT_TRUE(WriteOrientationProxy(c.string().c_str(), -175, more.data(), 5));
    EXPECT_FALSE(failed_c());
    EXPECT_EQ(-1, KeeperHandle(link));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// The proxy of the managed writer of SPKs (SpiceAPI.WriteEphemerisArcs), which made one unload_c of the file it replaces:
// a file loaded twice, and under a symbolic link, stayed in KEEPER (review of #706, measured on 9338a40 through
// Spacecraft.WriteEphemeris). It unloads every load that resolves through the file; another file stays loaded
TEST(API, UnloadEveryLoadProxyUnloadsEveryNameThatResolvesThroughTheFile)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A symbolic link needs a privilege on Windows";
#else
    auto folder = FreshFolder("ioa_k1r_cpp_every_load");
    const auto c = folder / "c.bsp";
    const auto d = folder / "d.bsp";
    const auto link = folder / "link.bsp";
    auto sv = EarthStates(3);
    ASSERT_TRUE(WriteEphemerisProxy(c.string().c_str(), -1999734, sv.data(), 3));
    ASSERT_TRUE(WriteEphemerisProxy(d.string().c_str(), -1999735, sv.data(), 3));
    std::filesystem::create_symlink(c, link);
    furnsh_c(c.string().c_str());
    furnsh_c(c.string().c_str());
    furnsh_c(link.string().c_str());
    furnsh_c(d.string().c_str());
    ASSERT_FALSE(failed_c());

    EXPECT_TRUE(UnloadEveryLoadProxy(c.string().c_str()));
    EXPECT_FALSE(failed_c());
    EXPECT_EQ(-1, KeeperHandle(c));
    EXPECT_EQ(-1, KeeperHandle(link));
    EXPECT_GT(KeeperHandle(d), 0);
    EXPECT_TRUE(UnloadKernelsProxy(d.string().c_str()));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// The rule both the native and the .NET layers apply to the names of the loaded kernels: a name resolves through a file
// when it is the same string, or an absolute name whose symbolic links, followed one at a time, reach the file's entry in
// its directory (its directory's links resolved, its own name kept). A hard link, the target of a link given as the file,
// a relative name and a name that does not exist do not
TEST(API, KernelNameResolvesThroughProxy)
{
#if defined(_WIN32)
    GTEST_SKIP() << "A symbolic link needs a privilege on Windows";
#else
    auto folder = FreshFolder("ioa_k1r_cpp_resolves");
    const auto c = folder / "c.bsp";
    const auto link = folder / "link.bsp";
    const auto chain = folder / "chain.bsp";
    const auto hard = folder / "hard.bsp";
    const auto linkedFolder = folder / "linked";
    const auto real = folder / "real";
    std::filesystem::create_directories(real);
    std::ofstream(c.string()) << "c";
    std::ofstream((real / "e.bsp").string()) << "e";
    std::filesystem::create_symlink(c, link);
    std::filesystem::create_symlink(link, chain);
    std::filesystem::create_hard_link(c, hard);
    std::filesystem::create_directory_symlink(real, linkedFolder);

    EXPECT_TRUE(KernelNameResolvesThroughProxy(c.string().c_str(), c.string().c_str()));
    EXPECT_TRUE(KernelNameResolvesThroughProxy(link.string().c_str(), c.string().c_str()));
    EXPECT_TRUE(KernelNameResolvesThroughProxy(chain.string().c_str(), c.string().c_str()));
    EXPECT_TRUE(KernelNameResolvesThroughProxy(chain.string().c_str(), link.string().c_str()));
    EXPECT_TRUE(KernelNameResolvesThroughProxy((linkedFolder / "e.bsp").string().c_str(), (real / "e.bsp").string().c_str()));
    EXPECT_TRUE(KernelNameResolvesThroughProxy((real / "e.bsp").string().c_str(), (linkedFolder / "e.bsp").string().c_str()));
    EXPECT_FALSE(KernelNameResolvesThroughProxy(c.string().c_str(), link.string().c_str()));
    EXPECT_FALSE(KernelNameResolvesThroughProxy(hard.string().c_str(), c.string().c_str()));
    EXPECT_FALSE(KernelNameResolvesThroughProxy("c.bsp", c.string().c_str()));
    EXPECT_TRUE(KernelNameResolvesThroughProxy("c.bsp", "c.bsp"));
    EXPECT_FALSE(KernelNameResolvesThroughProxy((folder / "missing.bsp").string().c_str(), c.string().c_str()));
    EXPECT_FALSE(failed_c());
    std::filesystem::remove_all(folder);
#endif
}

// Decision 102 of #668: whether SPICE holds a file, read from KEEPER's list (kdata_c) by the rule of the writers' unload
// (ResolvesThrough), unloading nothing. A file a loaded meta-kernel names by its absolute path is held, and so is the
// meta-kernel; a file loaded directly is held; a file SPICE does not hold, in the same folder or missing, is not; once the
// meta-kernel is unloaded its files are not. The .NET registry lists the meta-kernel only, so this read is the only one
// that sees its files. The references are the proxies' own load and unload and a variable of the text kernel, read by
// the next test where the CSPICE routines are exported
TEST(API, KernelHeldProxyFollowsKeeper)
{
    auto folder = FreshFolder("ioa_102_cpp_held");
    const auto held = folder / "held.tk";
    const auto direct = folder / "direct.tk";
    const auto other = folder / "other.tk";
    const auto metaKernel = folder / "user.tm";
    std::ofstream(held.string()) << "KPL/PCK\n\\begindata\nIOA_102_HELD = 1\n\\begintext\n";
    std::ofstream(direct.string()) << "KPL/PCK\n\\begindata\nIOA_102_DIRECT = 1\n\\begintext\n";
    std::ofstream(other.string()) << "KPL/PCK\n\\begindata\nIOA_102_OTHER = 1\n\\begintext\n";
    // The path in strings of 60 characters at most, each but the last ended by the continuation marker '+' (a string value
    // of a text kernel holds 80 characters at most; the temporary directory of macOS is long)
    std::string value;
    const auto path = held.string();
    for (size_t i = 0; i < path.size(); i += 60)
    {
        value += "'" + path.substr(i, 60) + (i + 60 < path.size() ? "+'\n" : "'");
    }
    std::ofstream(metaKernel.string()) << "KPL/MK\n\\begindata\nKERNELS_TO_LOAD = ( " << value << " )\n\\begintext\n";
    ASSERT_TRUE(LoadKernelsProxy(metaKernel.string().c_str()));
    ASSERT_TRUE(LoadKernelsProxy(direct.string().c_str()));

    bool answer{};
    ASSERT_TRUE(KernelHeldProxy(held.string().c_str(), &answer));
    EXPECT_TRUE(answer);
    ASSERT_TRUE(KernelHeldProxy(metaKernel.string().c_str(), &answer));
    EXPECT_TRUE(answer);
    ASSERT_TRUE(KernelHeldProxy(direct.string().c_str(), &answer));
    EXPECT_TRUE(answer);
    ASSERT_TRUE(KernelHeldProxy(other.string().c_str(), &answer));
    EXPECT_FALSE(answer);
    ASSERT_TRUE(KernelHeldProxy((folder / "missing.bsp").string().c_str(), &answer));
    EXPECT_FALSE(answer);
    // A query unloads nothing: asked again, the answers are the same
    ASSERT_TRUE(KernelHeldProxy(held.string().c_str(), &answer));
    EXPECT_TRUE(answer);

    ASSERT_TRUE(UnloadKernelsProxy(metaKernel.string().c_str()));
    ASSERT_TRUE(KernelHeldProxy(held.string().c_str(), &answer));
    EXPECT_FALSE(answer);
    ASSERT_TRUE(KernelHeldProxy(direct.string().c_str(), &answer));
    EXPECT_TRUE(answer);
    ASSERT_TRUE(UnloadKernelsProxy(direct.string().c_str()));
    ASSERT_TRUE(KernelHeldProxy(direct.string().c_str(), &answer));
    EXPECT_FALSE(answer);
    std::filesystem::remove_all(folder);
}

// Decision 102 of #668, where the CSPICE routines are exported: the query unloads nothing, neither the file it is asked
// about (its variable still in the pool) nor an SPK whose file was deleted, which a load or an unload would drop
// (KernelsLoader::UnloadDeletedBinaryKernels); a name whose symbolic link reaches the file asked about holds it, as for the
// writers' unload (ResolvesThrough), and a hard link does not
TEST(API, KernelHeldProxyUnloadsNothingAndFollowsSymbolicLinks)
{
#if defined(_WIN32)
    GTEST_SKIP() << "KEEPER's list and the kernel pool are read through the CSPICE routines the shared library exports on Linux and macOS only";
#else
    auto folder = FreshFolder("ioa_102_cpp_held_links");
    const auto text = folder / "held.tk";
    const auto link = folder / "link.tk";
    const auto hard = folder / "hard.tk";
    const auto spk = folder / "deleted.bsp";
    std::ofstream(text.string()) << "KPL/PCK\n\\begindata\nBODY1999102_RADII = ( 1.0 2.0 3.0 )\n\\begintext\n";
    std::filesystem::create_symlink(text, link);
    std::filesystem::create_hard_link(text, hard);
    auto sv = EarthStates(3);
    ASSERT_TRUE(WriteEphemerisProxy(spk.string().c_str(), -1999102, sv.data(), 3));
    ASSERT_TRUE(LoadKernelsProxy(link.string().c_str()));
    ASSERT_TRUE(LoadKernelsProxy(spk.string().c_str()));
    const SpiceInt handle = KeeperHandle(spk);
    ASSERT_GT(handle, 0);
    std::filesystem::remove(spk);

    bool answer{};
    ASSERT_TRUE(KernelHeldProxy(text.string().c_str(), &answer));
    EXPECT_TRUE(answer);
    ASSERT_TRUE(KernelHeldProxy(link.string().c_str(), &answer));
    EXPECT_TRUE(answer);
    ASSERT_TRUE(KernelHeldProxy(hard.string().c_str(), &answer));
    EXPECT_FALSE(answer);
    ASSERT_TRUE(KernelHeldProxy(spk.string().c_str(), &answer));
    EXPECT_TRUE(answer);

    EXPECT_TRUE(bodfnd_c(1999102, "RADII"));
    EXPECT_EQ(handle, KeeperHandle(spk));
    EXPECT_TRUE(DafHandleOpen(handle));
    EXPECT_FALSE(failed_c());

    ASSERT_TRUE(UnloadKernelsProxy(link.string().c_str()));
    EXPECT_EQ(-1, KeeperHandle(spk));
    reset_c();
    std::filesystem::remove_all(folder);
#endif
}

// #711 and #712: no C++ exception crosses P/Invoke from the element conversions, the TLE proxies and the body information,
// and no proxy that fails leaves SPICE failed for the next call. A centre of motion the native layer reads as a celestial
// body (CelestialBody(int)) threw SDKException out of the proxy when SPICE names no body of its id (exit code 134 of the .NET
// host), and, when the kernel pool has no GM for it, read the found flag and the name bodc2n_c leaves unwritten after the
// failed GM read (CSPICE bodc2n.c returns at once on a pending error). The proxies now return a NaN result with the message
// of the exception then SPICE's, SPICE reset. References: SPICE's names (bodc2n_c through GetCelestialBodyInfoProxy, whose
// record has the Id -1 for an id SPICE does not name, #672), the text of gm_de431.tpc (no BODY507_GM) and SPICE's messages
namespace
{
    // A text kernel of the given data under the temporary directory, written and loaded
    std::filesystem::path LoadTextKernel(const std::string &fileName, const std::string &data)
    {
        auto file = std::filesystem::temp_directory_path() / fileName;
        std::ofstream(file.string()) << "KPL/PCK\n\\begindata\n" << data << "\n\\begintext\n";
        EXPECT_TRUE(LoadKernelsProxy(file.string().c_str())) << GetLastErrorProxy();
        return file;
    }

    void UnloadTextKernel(const std::filesystem::path &file)
    {
        EXPECT_TRUE(UnloadKernelsProxy(file.string().c_str())) << GetLastErrorProxy();
        std::filesystem::remove(file);
    }

    // The message of the last proxy, nothing pending, and the next proxy succeeds: J2000 is SPICE's built-in frame 1
    void ExpectFailureReported(const std::string &text)
    {
        const std::string message = GetLastErrorProxy();
        const bool pending = TakePendingSpiceError();
        EXPECT_FALSE(pending);
        EXPECT_NE(std::string::npos, message.find(text)) << message;
        char name[33];
        EXPECT_TRUE(GetFrameNameProxy(1, name)) << GetLastErrorProxy();
        EXPECT_STREQ("J2000", name);
    }

    void ExpectNaN(const IO::Astrodynamics::API::DTO::StateVectorDTO &sv)
    {
        EXPECT_TRUE(std::isnan(sv.position.x));
        EXPECT_TRUE(std::isnan(sv.position.y));
        EXPECT_TRUE(std::isnan(sv.position.z));
        EXPECT_TRUE(std::isnan(sv.velocity.x));
        EXPECT_TRUE(std::isnan(sv.velocity.y));
        EXPECT_TRUE(std::isnan(sv.velocity.z));
    }

    IO::Astrodynamics::API::DTO::ConicOrbitalElementsDTO ConicsAbout(int centre)
    {
        IO::Astrodynamics::API::DTO::ConicOrbitalElementsDTO conics;
        conics.SetFrame("J2000");
        conics.epoch = 0.0;
        conics.perifocalDistance = 7.0e6;
        conics.eccentricity = 0.01;
        conics.inclination = 0.2;
        conics.ascendingNodeLongitude = 0.3;
        conics.periapsisArgument = 0.4;
        conics.meanAnomaly = 0.5;
        conics.centerOfMotionId = centre;
        return conics;
    }

    IO::Astrodynamics::API::DTO::EquinoctialElementsDTO EquinoctialAbout(int centre)
    {
        IO::Astrodynamics::API::DTO::EquinoctialElementsDTO eq;
        eq.SetFrame("J2000");
        eq.epoch = 0.0;
        eq.semiMajorAxis = 7.0e6;
        eq.h = 0.01;
        eq.k = 0.0;
        eq.p = 0.1;
        eq.q = 0.0;
        eq.L = 0.5;
        eq.periapsisLongitudeRate = 0.0;
        eq.ascendingNodeLongitudeRate = 0.0;
        eq.rightAscensionOfThePole = -IO::Astrodynamics::Constants::PI2;
        eq.declinationOfThePole = IO::Astrodynamics::Constants::PI2;
        eq.centerOfMotionId = centre;
        return eq;
    }

    // An identifier SPICE does not name, with a GM in the kernel pool
    constexpr int UnnamedCentre = -1999813;

    void ExpectUnnamed(int id)
    {
#if !defined(_WIN32)
        SpiceChar name[32]{};
        SpiceBoolean found{SPICETRUE};
        bodc2n_c(id, 32, name, &found);
        EXPECT_FALSE(found);
#endif
        EXPECT_EQ(-1, GetCelestialBodyInfoProxy(id).Id);
    }
}

TEST(API, ConvertConicElementsToStateVectorProxyOfAnUnnamedCentreWithAGmReturnsNaN)
{
    ExpectUnnamed(UnnamedCentre);
    auto kernel = LoadTextKernel("ioa_711_cpp_gm.tpc", "BODY-1999813_GM = ( 1.0E-10 )");
    IO::Astrodynamics::API::DTO::StateVectorDTO sv;
    EXPECT_NO_THROW(sv = ConvertConicElementsToStateVectorProxy(ConicsAbout(UnnamedCentre)));
    ExpectFailureReported("can't be found");
    ExpectNaN(sv);
    EXPECT_EQ(UnnamedCentre, sv.centerOfMotionId);
    UnloadTextKernel(kernel);
}

TEST(API, ConvertEquinoctialElementsToStateVectorProxyOfAnUnnamedCentreWithAGmReturnsNaN)
{
    ExpectUnnamed(UnnamedCentre);
    auto kernel = LoadTextKernel("ioa_711_cpp_gm_eq.tpc", "BODY-1999813_GM = ( 1.0E-10 )");
    IO::Astrodynamics::API::DTO::StateVectorDTO sv;
    EXPECT_NO_THROW(sv = ConvertEquinoctialElementsToStateVectorProxy(EquinoctialAbout(UnnamedCentre)));
    ExpectFailureReported("can't be found");
    ExpectNaN(sv);
    EXPECT_EQ(UnnamedCentre, sv.centerOfMotionId);
    UnloadTextKernel(kernel);
}

// ELARA (507): named by SPICE, BODY507_RADII in pck00011.tpc, no BODY507_GM in gm_de431.tpc. Before, both conversions
// returned the zero state, silently (measured from .NET on 46e6975), the found flag of the name read undefined
TEST(API, ConvertConicElementsToStateVectorProxyOfACentreWithoutGmReturnsNaN)
{
    ASSERT_TRUE(KernelTextValues("gm_de431.tpc", "BODY507_GM").empty());
    ASSERT_EQ(507, GetCelestialBodyInfoProxy(507).Id);
    IO::Astrodynamics::API::DTO::StateVectorDTO sv;
    EXPECT_NO_THROW(sv = ConvertConicElementsToStateVectorProxy(ConicsAbout(507)));
    // The whole message, the same on every run (#714: before, "can't be found" on some runs only)
    EXPECT_STREQ("CelestialItem id507 can't be read: The variable BODY507_GM could not be found in the kernel pool.", GetLastErrorProxy());
    ExpectFailureReported("BODY507_GM");
    ExpectNaN(sv);
}

TEST(API, ConvertEquinoctialElementsToStateVectorProxyOfACentreWithoutGmReturnsNaN)
{
    ASSERT_TRUE(KernelTextValues("gm_de431.tpc", "BODY507_GM").empty());
    IO::Astrodynamics::API::DTO::StateVectorDTO sv;
    EXPECT_NO_THROW(sv = ConvertEquinoctialElementsToStateVectorProxy(EquinoctialAbout(507)));
    EXPECT_STREQ("CelestialItem id507 can't be read: The variable BODY507_GM could not be found in the kernel pool.", GetLastErrorProxy());
    ExpectFailureReported("BODY507_GM");
    ExpectNaN(sv);
}

// The 33334 set of Data/Sgp4Reference (checksums recomputed): Vallado's SGP4 error 3 and CSPICE's BADPECCENTRICITY at its
// epoch (tools/sgp4_reference). Before, the state proxy returned the zero state, its SPICE message dropped
static const char *const FailedSgp4Line1 = "1 33334U 78066F   06174.85818871  .00000620  00000-0  10000-3 0  6806";
static const char *const FailedSgp4Line2 = "2 33334  68.4714 236.1303 5602877 123.7484 302.5767  0.00001000 67521";

TEST(API, ConvertTLEToStateVectorProxyOfAFailedSgp4ReturnsNaN)
{
    IO::Astrodynamics::API::DTO::StateVectorDTO sv;
    EXPECT_NO_THROW(sv = ConvertTLEToStateVectorProxy("ERR", FailedSgp4Line1, FailedSgp4Line2, 2.0e8));
    // Taken before ExpectFailureReported, whose next proxy clears it (#714)
    const std::string message = GetLastErrorProxy();
    std::cout << "MESSAGE #711 SGP4 error of 33334: " << message << std::endl;
    ExpectFailureReported("");
    EXPECT_NE("", message);
    ExpectNaN(sv);
}

TEST(API, GetTLEElementsProxyOfAFailedSgp4ReturnsNaN)
{
    IO::Astrodynamics::API::DTO::TLEElementsDTO elements;
    EXPECT_NO_THROW(elements = GetTLEElementsProxy("ERR", FailedSgp4Line1, FailedSgp4Line2));
    const std::string message = GetLastErrorProxy();
    ExpectFailureReported("");
    EXPECT_NE("", message);
    EXPECT_TRUE(std::isnan(elements.Epoch));
    EXPECT_TRUE(std::isnan(elements.A));
    EXPECT_TRUE(std::isnan(elements.E));
    EXPECT_TRUE(std::isnan(elements.I));
    EXPECT_TRUE(std::isnan(elements.O));
    EXPECT_TRUE(std::isnan(elements.W));
    EXPECT_TRUE(std::isnan(elements.M));
    EXPECT_TRUE(std::isnan(elements.BalisticCoefficient));
    EXPECT_TRUE(std::isnan(elements.DragTerm));
    EXPECT_TRUE(std::isnan(elements.SecondDerivativeOfMeanMotion));
}

// conics_c signals SPICE(BADGM) for a GM that is not positive (CONICS: "The value of GM supplied was non-positive."). Before,
// the proxy did not check SPICE: it returned the state conics_c never wrote and left SPICE failed, so that the next call,
// GetCelestialBodyInfoProxy(399), returned the record of Id -1 with an empty name (measured on a77531f)
TEST(API, ConvertConicElementsToStateVectorAtEpochProxyOfANonPositiveGmReturnsNaN)
{
    IO::Astrodynamics::API::DTO::StateVectorDTO sv;
    EXPECT_NO_THROW(sv = ConvertConicElementsToStateVectorAtEpochProxy(ConicsAbout(399), 100.0, 0.0));
    const std::string message = GetLastErrorProxy();
    std::cout << "MESSAGE #711 conics_c of a GM of 0: " << message << std::endl;
    const auto earth = GetCelestialBodyInfoProxy(399);
    EXPECT_EQ(399, earth.Id);
    EXPECT_STREQ("EARTH", earth.Name);
    EXPECT_NE(std::string::npos, message.find("GM supplied was non-positive")) << message;
    ExpectNaN(sv);
    EXPECT_EQ(399, sv.centerOfMotionId);
    EXPECT_EQ(100.0, sv.epoch);
    EXPECT_STREQ("J2000", sv.inertialFrame);
    EXPECT_FALSE(TakePendingSpiceError());
}

// GALILEO ORBITER (-77), a built-in SPICE name (NAIF IDs Required Reading): the search of its centre of motion threw
// InvalidArgumentException out of the proxy. The record has the Id -1 now, as for an id SPICE does not name
TEST(API, GetCelestialBodyInfoProxyOfANamedSpacecraftReturnsNoRecord)
{
#if !defined(_WIN32)
    SpiceChar name[32]{};
    SpiceBoolean found{SPICEFALSE};
    bodc2n_c(-77, 32, name, &found);
    ASSERT_TRUE(found);
    ASSERT_STREQ("GALILEO ORBITER", name);
#endif
    IO::Astrodynamics::API::DTO::CelestialBodyDTO res;
    EXPECT_NO_THROW(res = GetCelestialBodyInfoProxy(-77));
    ExpectFailureReported("Invalid Naif Id");
    EXPECT_EQ(-1, res.Id);
    EXPECT_STREQ("", res.Name);
    EXPECT_EQ(0.0, res.GM);
}

// #931 (decided by S. Guillet, 2026-12-07): the record of an identifier a kernel names follows the .NET identifier rules on
// both sides of 1000000000, the first star of the library. A text kernel of this test names 999999999, 1000000000 and
// 1000000001 (no kernel of the tests names them, nor SPICE's built-in names, checked by bodc2n_c before the load): the first
// is an asteroid about the Sun and the solar system barycentre; the other two have no record, the Id -1 and the message of
// the search of the centre of motion, as a named spacecraft (before, the Sun and 0, which the .NET searches did not give)
TEST(API, GetCelestialBodyInfoProxyStopsTheAsteroidsBelowTheStars)
{
#if !defined(_WIN32)
    for (int id: {999999999, 1000000000, 1000000001})
    {
        SpiceChar name[32]{};
        SpiceBoolean found{SPICETRUE};
        bodc2n_c(id, 32, name, &found);
        ASSERT_FALSE(found) << id;
    }
#endif
    const auto file = LoadTextKernel("ioa_931_cpp_names.tpc",
                                     "NAIF_BODY_NAME += ( 'IOA 931 ASTEROID', 'IOA 931 STAR 0', 'IOA 931 STAR 1' )\n"
                                     "NAIF_BODY_CODE += ( 999999999, 1000000000, 1000000001 )");

    const auto asteroid = GetCelestialBodyInfoProxy(999999999);
    EXPECT_STREQ("", GetLastErrorProxy());
    EXPECT_EQ(999999999, asteroid.Id);
    EXPECT_STREQ("IOA 931 ASTEROID", asteroid.Name);
    EXPECT_EQ(10, asteroid.CenterOfMotionId);
    EXPECT_EQ(0, asteroid.BarycenterOfMotionId);

    for (int id: {1000000000, 1000000001})
    {
        IO::Astrodynamics::API::DTO::CelestialBodyDTO res;
        EXPECT_NO_THROW(res = GetCelestialBodyInfoProxy(id));
        ExpectFailureReported("Invalid Naif Id : " + std::to_string(id));
        EXPECT_EQ(-1, res.Id) << id;
        EXPECT_STREQ("", res.Name) << id;
        EXPECT_EQ(-1, res.CenterOfMotionId) << id;
        EXPECT_EQ(-1, res.BarycenterOfMotionId) << id;
    }

    UnloadTextKernel(file);
}

// #712: a failed ReadOrientationProxy left SPICE failed (ckgp_c's error after the fallback), so that the next native call
// failed with that stale message, and reported "No orientation found" instead of SPICE's message. A CK of a native
// spacecraft (its clock written and loaded by its constructor) read in a frame SPICE does not know: false, SPICE's message
// (SPICE(UNKNOWNFRAME) of ckgpav_c --> CKGPAV --> FRMCHG, "The number 0 is not a recognized id-code for a reference frame.",
// the frame name read as the id 0; measured with CSPICE N0067), nothing pending, and the next proxy, a load, succeeds. The same CK read in J2000 first: the ordinary read is unchanged
TEST(API, ReadOrientationProxyOfAnUnknownFrameReturnsSpicesMessageAndLeavesNothingPending)
{
    auto folder = FreshFolder("ioa_712_cpp_ck");
    {
        const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
        std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbit = std::make_unique<
            IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                               IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                               IO::Astrodynamics::Time::TDB(0.0s),
                                                               IO::Astrodynamics::Frames::InertialFrames::ICRF());
        IO::Astrodynamics::Body::Spacecraft::Spacecraft spacecraft(-1999811, "IOA712CK", 1000.0, 3000.0, folder.string(),
                                                                   std::move(orbit));
        const auto ck = folder / "o.bc";
        auto records = Records(3);
        ASSERT_TRUE(WriteOrientationProxy(ck.string().c_str(), -1999811, records.data(), 3)) << GetLastErrorProxy();
        ASSERT_TRUE(LoadKernelsProxy(ck.string().c_str())) << GetLastErrorProxy();

        IO::Astrodynamics::API::DTO::WindowDTO window{};
        window.start = 0.0;
        window.end = 2.0;
        IO::Astrodynamics::API::DTO::StateOrientationDTO so[3];
        ASSERT_TRUE(ReadOrientationOverWindow(window, -1999811, 0.0, "J2000", 1.0, so)) << GetLastErrorProxy();
        EXPECT_EQ(1.0, std::abs(so[2].orientation.w));

        bool res = true;
        EXPECT_NO_THROW(res = ReadOrientationOverWindow(window, -1999811, 0.0, "NOPE_FRAME", 1.0, so));
        EXPECT_FALSE(res);
        std::cout << "MESSAGE #712 ReadOrientationProxy in an unknown frame: " << GetLastErrorProxy() << std::endl;
        ExpectFailureReported("is not a recognized id-code for a reference frame");
        auto kernel = LoadTextKernel("ioa_712_cpp_after.tpc", "IOA712_VALUE = ( 1.0 )");
        UnloadTextKernel(kernel);
        EXPECT_TRUE(UnloadKernelsProxy(ck.string().c_str())) << GetLastErrorProxy();
    }
    std::filesystem::remove_all(folder);
}

// No clock for the spacecraft: SPICE's KERNELVARNOTFOUND of SCLK_DATA_TYPE_1999812 was reset by the fallback and lost
TEST(API, ReadOrientationProxyWithoutAClockReturnsSpicesMessage)
{
    IO::Astrodynamics::API::DTO::WindowDTO window{};
    window.start = 0.0;
    window.end = 2.0;
    IO::Astrodynamics::API::DTO::StateOrientationDTO so[3];
    bool res = true;
    EXPECT_NO_THROW(res = ReadOrientationOverWindow(window, -1999812, 0.0, "J2000", 1.0, so));
    EXPECT_FALSE(res);
    std::cout << "MESSAGE #712 ReadOrientationProxy without a clock: " << GetLastErrorProxy() << std::endl;
    ExpectFailureReported("SCLK_DATA_TYPE_");
    auto kernel = LoadTextKernel("ioa_712_cpp_after_clock.tpc", "IOA712_CLOCK_VALUE = ( 1.0 )");
    UnloadTextKernel(kernel);
}

// #714: lastError held the message of the last failure until another failure replaced it, so that a proxy that failed
// without a message of its own, or the .NET layer reading the message after a later successful call, reported the failure
// of another call, about another body. Each proxy that reports through lastError now clears it when it starts: after a
// failure (a conversion about ELARA, whose GM gm_de431.tpc lacks), every one of them that succeeds leaves it empty
namespace
{
    void FailAConversion()
    {
        ConvertConicElementsToStateVectorProxy(ConicsAbout(507));
        ASSERT_STRNE("", GetLastErrorProxy());
        ASSERT_STREQ("SPICE(KERNELVARNOTFOUND)", GetLastErrorShortProxy());
    }

    // The proxy succeeds and leaves lastError empty after a failure
    void ExpectClearedBy(const std::string &proxy, const std::function<bool()> &succeeds)
    {
        FailAConversion();
        EXPECT_TRUE(succeeds()) << proxy;
        EXPECT_STREQ("", GetLastErrorProxy()) << proxy;
        EXPECT_STREQ("", GetLastErrorShortProxy()) << proxy;
        EXPECT_STREQ("", GetLastErrorLongProxy()) << proxy;
    }

    bool IsFinite(const IO::Astrodynamics::API::DTO::StateVectorDTO &sv)
    {
        return std::isfinite(sv.position.x) && std::isfinite(sv.position.y) && std::isfinite(sv.position.z) &&
               std::isfinite(sv.velocity.x) && std::isfinite(sv.velocity.y) && std::isfinite(sv.velocity.z);
    }

    IO::Astrodynamics::API::DTO::StateVectorDTO EarthState()
    {
        IO::Astrodynamics::API::DTO::StateVectorDTO sv;
        sv.position = {7.0e6, 0.0, 0.0};
        sv.velocity = {0.0, 7.5e3, 0.0};
        sv.epoch = 0.0;
        sv.centerOfMotionId = 399;
        sv.SetFrame("J2000");
        return sv;
    }

    const char *const IssLine1 = "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054";
    const char *const IssLine2 = "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703";
}

TEST(API, EveryReportingProxyThatSucceedsClearsTheLastError)
{
    const double earthGm = GetCelestialBodyInfoProxy(399).GM;
    ExpectClearedBy("ConvertConicElementsToStateVectorProxy", [] { return IsFinite(ConvertConicElementsToStateVectorProxy(ConicsAbout(399))); });
    ExpectClearedBy("ConvertEquinoctialElementsToStateVectorProxy",
                    [] { return IsFinite(ConvertEquinoctialElementsToStateVectorProxy(EquinoctialAbout(399))); });
    ExpectClearedBy("ConvertConicElementsToStateVectorAtEpochProxy",
                    [earthGm] { return IsFinite(ConvertConicElementsToStateVectorAtEpochProxy(ConicsAbout(399), 100.0, earthGm)); });
    ExpectClearedBy("ConvertStateVectorToConicOrbitalElementProxy",
                    [earthGm] { return std::isfinite(ConvertStateVectorToConicOrbitalElementProxy(EarthState(), earthGm).eccentricity); });
    ExpectClearedBy("Propagate2BodiesProxy", [earthGm] { return IsFinite(Propagate2BodiesProxy(EarthState(), earthGm, 60.0)); });
    ExpectClearedBy("ConvertTLEToStateVectorProxy", [] { return IsFinite(ConvertTLEToStateVectorProxy("ISS", IssLine1, IssLine2, 664440682.0)); });
    ExpectClearedBy("GetTLEElementsProxy", [] { return std::isfinite(GetTLEElementsProxy("ISS", IssLine1, IssLine2).Epoch); });
    ExpectClearedBy("GetCelestialBodyInfoProxy", [] { return GetCelestialBodyInfoProxy(399).Id == 399; });
    ExpectClearedBy("TransformFrameProxy", [] { return std::isfinite(TransformFrameProxy("J2000", "ITRF93", 0.0).Rotation.w); });
    ExpectClearedBy("ReadEphemerisAtGivenEpochProxy", [] { return IsFinite(ReadEphemerisAtGivenEpochProxy(0.0, 399, 301, "J2000", "NONE")); });
    ExpectClearedBy("ReadEphemerisProxy", []
    {
        IO::Astrodynamics::API::DTO::WindowDTO window{};
        window.start = 0.0;
        window.end = 60.0;
        IO::Astrodynamics::API::DTO::StateVectorDTO sv[2];
        return ReadEphemerisOverWindow(window, 399, 301, "J2000", "NONE", 60.0, sv);
    });
    ExpectClearedBy("GetFrameNameProxy", []
    {
        char name[33];
        return GetFrameNameProxy(1, name);
    });
    ExpectClearedBy("GetFrameInfoProxy", []
    {
        int id, center, frameClass;
        return GetFrameInfoProxy("J2000", &id, &center, &frameClass);
    });
    ExpectClearedBy("FindWindowsOnDistanceConstraintProxy", []
    {
        IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
        return FindWindowsOnDistanceConstraintProxy(SearchWindow("2007 JAN 1", "2007 JAN 2"), 399, 301, ">", 1.0, "NONE", 3600.0, windows, 1000, &windowCount);
    });
    ExpectClearedBy("FindWindowsOnCoordinateConstraintProxy", []
    {
        IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
        return FindWindowsOnCoordinateConstraintProxy(SearchWindow("2024 MAR 1", "2024 MAR 2"), 399, 301, "J2000", "RECTANGULAR", "Z", "<",
                                                      0.0, 0.0, "NONE", 3600.0, windows, 1000, &windowCount);
    });
    ExpectClearedBy("FindWindowsOnOccultationConstraintProxy", []
    {
        IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
        return FindWindowsOnOccultationConstraintProxy(SearchWindow("2001 DEC 14", "2001 DEC 15"), 399, 10, "IAU_SUN", "ELLIPSOID", 301,
                                                       "IAU_MOON", "ELLIPSOID", "ANY", "LT", 3600.0, windows, 1000, &windowCount);
    });
    ExpectClearedBy("FindWindowsOnIlluminationConstraintProxy", []
    {
        IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
        IO::Astrodynamics::API::DTO::PlanetodeticDTO geodetic(2.2 * IO::Astrodynamics::Constants::DEG_RAD,
                                                              48.0 * IO::Astrodynamics::Constants::DEG_RAD, 0.0);
        return FindWindowsOnIlluminationConstraintProxy(SearchWindow("2021 MAY 17", "2021 MAY 18"), 10, "SUN", 399, "IAU_EARTH", geodetic,
                                                        "INCIDENCE", "<", IO::Astrodynamics::Constants::PI2, 0.0, "NONE", 3600.0,
                                                        "Ellipsoid", windows, 1000, &windowCount);
    });
    const auto kernel = std::filesystem::temp_directory_path() / "ioa_714_cpp_clear.tpc";
    std::ofstream(kernel.string()) << "KPL/PCK\n\\begindata\nIOA714_CLEAR = ( 1.0 )\n\\begintext\n";
    ExpectClearedBy("LoadKernelsProxy", [&kernel] { return LoadKernelsProxy(kernel.string().c_str()); });
    ExpectClearedBy("UnloadKernelsProxy", [&kernel] { return UnloadKernelsProxy(kernel.string().c_str()); });
    ExpectClearedBy("UnloadEveryLoadProxy", [&kernel] { return UnloadEveryLoadProxy(kernel.string().c_str()); });
    ExpectClearedBy("KernelHeldProxy", [&kernel] { bool held{}; return KernelHeldProxy(kernel.string().c_str(), &held); });
    std::filesystem::remove(kernel);
    auto folder = FreshFolder("ioa_714_cpp_clear_spk");
    const auto spk = folder / "e.bsp";
    auto states = EarthStates(5);
    ExpectClearedBy("WriteEphemerisProxy", [&spk, &states] { return WriteEphemerisProxy(spk.string().c_str(), -1999714, states.data(), 5); });
    std::filesystem::remove_all(folder);

    // The CK pair (review of #714: these four proxies were not exercised): a native spacecraft writes and loads its clock, its
    // CK is written, loaded and read back at the epochs of its records
    auto ckFolder = FreshFolder("ioa_714_cpp_clear_ck");
    {
        const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
        std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbit = std::make_unique<
            IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                               IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                               IO::Astrodynamics::Time::TDB(0.0s),
                                                               IO::Astrodynamics::Frames::InertialFrames::ICRF());
        IO::Astrodynamics::Body::Spacecraft::Spacecraft spacecraft(-1999714, "IOA714CK", 1000.0, 3000.0, ckFolder.string(),
                                                                   std::move(orbit));
        const auto ck = ckFolder / "o.bc";
        auto records = Records(3);
        ExpectClearedBy("WriteOrientationProxy", [&ck, &records] { return WriteOrientationProxy(ck.string().c_str(), -1999714, records.data(), 3); });
        ASSERT_TRUE(LoadKernelsProxy(ck.string().c_str())) << GetLastErrorProxy();
        ExpectClearedBy("ReadOrientationProxy", []
        {
            IO::Astrodynamics::API::DTO::WindowDTO window{};
            window.start = 0.0;
            window.end = 2.0;
            IO::Astrodynamics::API::DTO::StateOrientationDTO so[3];
            return ReadOrientationOverWindow(window, -1999714, 0.0, "J2000", 1.0, so);
        });
        EXPECT_TRUE(UnloadKernelsProxy(ck.string().c_str())) << GetLastErrorProxy();
    }
    std::filesystem::remove_all(ckFolder);

    // A field of view: an instrument kernel of a circle of 10 degrees about +Z of J2000, the Moon seen from the Earth
    const auto ik = std::filesystem::temp_directory_path() / "ioa_714_cpp_clear.ti";
    std::ofstream(ik.string()) << "KPL/IK\n\\begindata\n"
                                  "INS-999714_FOV_FRAME = 'J2000'\nINS-999714_FOV_SHAPE = 'CIRCLE'\n"
                                  "INS-999714_BORESIGHT = ( 0.0 0.0 1.0 )\nINS-999714_FOV_CLASS_SPEC = 'ANGLES'\n"
                                  "INS-999714_FOV_REF_VECTOR = ( 1.0 0.0 0.0 )\nINS-999714_FOV_REF_ANGLE = ( 10.0 )\n"
                                  "INS-999714_FOV_ANGLE_UNITS = 'DEGREES'\n\\begintext\n";
    ASSERT_TRUE(LoadKernelsProxy(ik.string().c_str())) << GetLastErrorProxy();
    ExpectClearedBy("FindWindowsInFieldOfViewConstraintProxy", []
    {
        IO::Astrodynamics::API::DTO::WindowDTO windows[1000];
        return FindWindowsInFieldOfViewConstraintProxy(SearchWindow("2024 MAR 1", "2024 MAR 2"), 399, -999714, 301, "IAU_MOON",
                                                       "ELLIPSOID", "NONE", 3600.0, windows, 1000, &windowCount);
    });
    EXPECT_TRUE(UnloadKernelsProxy(ik.string().c_str())) << GetLastErrorProxy();
    std::filesystem::remove(ik);

    EXPECT_FALSE(TakePendingSpiceError());
}

// #714: Propagate2BodiesProxy and ConvertStateVectorToConicOrbitalElementProxy activated no error management, checked SPICE
// only to reset it, and returned the arrays prop2b_c and oscltx_c never wrote. As the first native call of a process, SPICE's
// default action (ABORT, SPICE Error Handling Required Reading) ended the process with exit code 1; after another proxy, they
// returned the stack's contents (about 7e-310) with no message. They now return a NaN result with SPICE's message. The
// references are the errors of CSPICE N0067: prop2b.c signals SPICE(NONPOSITIVEMASS) for a GM not above 0,
// SPICE(ZEROPOSITION), SPICE(ZEROVELOCITY) and, for r parallel to v, SPICE(NONCONICMOTION), all four with no long message;
// oscelt.c (through oscltx_c) signals SPICE(NONPOSITIVEMASS) "MU = #; non-positive gravitational parameter" and
// SPICE(DEGENERATECASE) "Zero vector for input position vector.", "Zero vector for input velocity vector." and "Input position
// and velocity are too close to parallel"
namespace
{
    IO::Astrodynamics::API::DTO::StateVectorDTO TwoBodyState(double x, double vx, double vy)
    {
        IO::Astrodynamics::API::DTO::StateVectorDTO sv;
        sv.position = {x, 0.0, 0.0};
        sv.velocity = {vx, vy, 0.0};
        sv.epoch = 100.0;
        sv.centerOfMotionId = 399;
        sv.SetFrame("J2000");
        return sv;
    }

    constexpr double EarthGm = 3.986004418e14;

    bool IsNaN(const IO::Astrodynamics::API::DTO::StateVectorDTO &sv)
    {
        return std::isnan(sv.position.x) && std::isnan(sv.position.y) && std::isnan(sv.position.z) && std::isnan(sv.velocity.x) &&
               std::isnan(sv.velocity.y) && std::isnan(sv.velocity.z);
    }

    bool IsNaN(const IO::Astrodynamics::API::DTO::ConicOrbitalElementsDTO &elements)
    {
        return std::isnan(elements.perifocalDistance) && std::isnan(elements.eccentricity) && std::isnan(elements.inclination) &&
               std::isnan(elements.ascendingNodeLongitude) && std::isnan(elements.periapsisArgument) && std::isnan(elements.meanAnomaly) &&
               std::isnan(elements.trueAnomaly) && std::isnan(elements.semiMajorAxis) && std::isnan(elements.orbitalPeriod);
    }

    // The failed propagation: a NaN state at the epoch plus dt, the centre and the frame as given, and SPICE's message
    void ExpectPropagationFails(const IO::Astrodynamics::API::DTO::StateVectorDTO &sv, double gm, const std::string &message)
    {
        IO::Astrodynamics::API::DTO::StateVectorDTO res;
        EXPECT_NO_THROW(res = Propagate2BodiesProxy(sv, gm, 60.0));
        EXPECT_STREQ(message.c_str(), GetLastErrorProxy());
        ExpectFailureReported(message);
        ExpectNaN(res);
        EXPECT_EQ(160.0, res.epoch);
        EXPECT_EQ(399, res.centerOfMotionId);
        EXPECT_STREQ("J2000", res.inertialFrame);
    }

    // The failed conversion: NaN elements, the epoch, the centre and the frame as given, and SPICE's message
    void ExpectConversionFails(const IO::Astrodynamics::API::DTO::StateVectorDTO &sv, double gm, const std::string &text)
    {
        IO::Astrodynamics::API::DTO::ConicOrbitalElementsDTO res;
        EXPECT_NO_THROW(res = ConvertStateVectorToConicOrbitalElementProxy(sv, gm));
        std::cout << "MESSAGE #714 oscltx_c: " << GetLastErrorProxy() << std::endl;
        ExpectFailureReported(text);
        EXPECT_TRUE(IsNaN(res));
        EXPECT_EQ(100.0, res.epoch);
        EXPECT_EQ(399, res.centerOfMotionId);
        EXPECT_STREQ("J2000", res.frame);
    }
}

TEST(API, Propagate2BodiesProxyOfAStateOutsideTheDomainOfProp2bReturnsNaN)
{
    // prop2b.c signals these four with no long message: the short one is the message (before, a failed SPICE call whose long
    // message is empty was reported as a success by ReportNativeErrors)
    ExpectPropagationFails(TwoBodyState(7.0e6, 0.0, 7.5e3), 0.0, "SPICE(NONPOSITIVEMASS)");
    ExpectPropagationFails(TwoBodyState(7.0e6, 0.0, 7.5e3), -EarthGm, "SPICE(NONPOSITIVEMASS)");
    ExpectPropagationFails(TwoBodyState(0.0, 0.0, 7.5e3), EarthGm, "SPICE(ZEROPOSITION)");
    ExpectPropagationFails(TwoBodyState(7.0e6, 0.0, 0.0), EarthGm, "SPICE(ZEROVELOCITY)");
    ExpectPropagationFails(TwoBodyState(7.0e6, 7.5e3, 0.0), EarthGm, "SPICE(NONCONICMOTION)");
}

// R03 of #668: a proxy that reports SPICE's error keeps SPICE's short and long messages beside its message, so that the .NET
// layer throws SpiceException with both. The references are SPICE's own messages, read from CSPICE after the same call (Linux
// and macOS; the Windows DLL exports no CSPICE routine)
namespace
{
    struct SpiceMessages
    {
        std::string shortMessage;
        std::string longMessage;
    };

#if !defined(_WIN32)
    // SPICE's messages of the call, read from CSPICE, SPICE reset; the error action RETURN is set by the proxy called before
    template<typename Call>
    SpiceMessages SpiceMessagesOf(Call call)
    {
        call();
        EXPECT_TRUE(failed_c());
        SpiceChar shortMessage[SPICE_ERROR_SMSGLN]{};
        SpiceChar longMessage[SPICE_ERROR_LMSGLN]{};
        getmsg_c("SHORT", SPICE_ERROR_SMSGLN, shortMessage);
        getmsg_c("LONG", SPICE_ERROR_LMSGLN, longMessage);
        reset_c();
        return {shortMessage, longMessage};
    }
#endif
}

TEST(API, AFailedTransformReportsSpicesShortAndLongMessages)
{
    const auto res = TransformFrameProxy("J2000", "IOA_R03_NO_FRAME", 0.0);
    EXPECT_TRUE(std::isnan(res.Rotation.w));
    const std::string message = GetLastErrorProxy();
    const std::string shortMessage = GetLastErrorShortProxy();
    const std::string longMessage = GetLastErrorLongProxy();
    EXPECT_EQ("SPICE(UNKNOWNFRAME)", shortMessage);
    EXPECT_NE(std::string::npos, longMessage.find("IOA_R03_NO_FRAME")) << longMessage;
    EXPECT_EQ(message, longMessage);
#if !defined(_WIN32)
    const auto spice = SpiceMessagesOf([]
    {
        SpiceDouble xform[6][6];
        sxform_c("J2000", "IOA_R03_NO_FRAME", 0.0, xform);
    });
    EXPECT_EQ(spice.shortMessage, shortMessage);
    EXPECT_EQ(spice.longMessage, longMessage);
#endif
    EXPECT_FALSE(TakePendingSpiceError());
}

// prop2b_c signals SPICE(NONPOSITIVEMASS) with no long message (#714): the short message is the message, the long one empty
TEST(API, AFailedTwoBodyPropagationReportsSpicesShortMessageAndAnEmptyLongOne)
{
    Propagate2BodiesProxy(TwoBodyState(7.0e6, 0.0, 7.5e3), 0.0, 60.0);
    EXPECT_STREQ("SPICE(NONPOSITIVEMASS)", GetLastErrorProxy());
    EXPECT_STREQ("SPICE(NONPOSITIVEMASS)", GetLastErrorShortProxy());
    EXPECT_STREQ("", GetLastErrorLongProxy());
#if !defined(_WIN32)
    const auto spice = SpiceMessagesOf([]
    {
        SpiceDouble state[6] = {7.0e3, 0.0, 0.0, 0.0, 7.5, 0.0};
        SpiceDouble propagated[6];
        prop2b_c(0.0, state, 60.0, propagated);
    });
    EXPECT_EQ("SPICE(NONPOSITIVEMASS)", spice.shortMessage);
    EXPECT_EQ("", spice.longMessage);
#endif
}

// ReadEphemerisProxy reports the message of its first failed epoch (#714): its short and long messages are those of that epoch
TEST(API, AFailedEphemerisReadReportsTheMessagesOfItsFirstFailedEpoch)
{
    // Outside the coverage of the test kernels: each epoch a NaN state, the call true (the .NET layer throws on the NaN, #454)
    const double epochs[2] = {1.0e11, 2.0e11};
    IO::Astrodynamics::API::DTO::StateVectorDTO sv[2];
    EXPECT_TRUE(ReadEphemerisProxy(epochs, 2, 399, 301, "J2000", "NONE", sv));
    EXPECT_TRUE(std::isnan(sv[0].position.x));
    EXPECT_TRUE(std::isnan(sv[1].position.x));
    const std::string message = GetLastErrorProxy();
    EXPECT_STREQ("SPICE(SPKINSUFFDATA)", GetLastErrorShortProxy());
    EXPECT_EQ(message, std::string(GetLastErrorLongProxy()));
#if !defined(_WIN32)
    const auto first = SpiceMessagesOf([]
    {
        SpiceDouble state[6];
        SpiceDouble lt;
        spkezr_c("301", 1.0e11, "J2000", "NONE", "399", state, &lt);
    });
    const auto second = SpiceMessagesOf([]
    {
        SpiceDouble state[6];
        SpiceDouble lt;
        spkezr_c("301", 2.0e11, "J2000", "NONE", "399", state, &lt);
    });
    EXPECT_NE(first.longMessage, second.longMessage);
    EXPECT_EQ(first.shortMessage, std::string(GetLastErrorShortProxy()));
    EXPECT_EQ(first.longMessage, message);
#endif
}

// A failure that is not SPICE's (a rule of the proxy, a C++ exception with nothing pending): no short or long message
TEST(API, AFailureThatIsNotSpicesReportsNoSpiceMessage)
{
    IO::Astrodynamics::API::DTO::StateVectorDTO sv[1];
    TransformFrameProxy("J2000", "IOA_R03_NO_FRAME", 0.0);
    ASSERT_STRNE("", GetLastErrorShortProxy());
    EXPECT_FALSE(ReadEphemerisProxy(nullptr, -1, 399, 301, "J2000", "NONE", sv));
    EXPECT_STREQ("The number of epochs must not be negative", GetLastErrorProxy());
    EXPECT_STREQ("", GetLastErrorShortProxy());
    EXPECT_STREQ("", GetLastErrorLongProxy());

    TransformFrameProxy("J2000", "IOA_R03_NO_FRAME", 0.0);
    const auto res = GetCelestialBodyInfoProxy(-77);
    EXPECT_EQ(-1, res.Id);
    EXPECT_NE(std::string::npos, std::string(GetLastErrorProxy()).find("Invalid Naif Id")) << GetLastErrorProxy();
    EXPECT_STREQ("", GetLastErrorShortProxy());
    EXPECT_STREQ("", GetLastErrorLongProxy());
}

TEST(API, ConvertStateVectorToConicOrbitalElementProxyOfAStateOutsideTheDomainOfOscltxReturnsNaN)
{
    ExpectConversionFails(TwoBodyState(7.0e6, 0.0, 7.5e3), 0.0, "non-positive gravitational parameter");
    ExpectConversionFails(TwoBodyState(7.0e6, 0.0, 7.5e3), -EarthGm, "non-positive gravitational parameter");
    ExpectConversionFails(TwoBodyState(0.0, 0.0, 7.5e3), EarthGm, "Zero vector for input position vector.");
    ExpectConversionFails(TwoBodyState(7.0e6, 0.0, 0.0), EarthGm, "Zero vector for input velocity vector.");
    ExpectConversionFails(TwoBodyState(7.0e6, 7.5e3, 0.0), EarthGm, "Input position and velocity are too close to parallel");
}

// The first native call of a process: the child gtest starts (threadsafe style) runs main, which loads the kernels through
// KernelsLoader and sets no error action, then the proxy, the first to set it. Exit 0 when the result is NaN with SPICE's
// message, 2 otherwise; before, SPICE's ABORT ended the child with exit code 1
TEST(API, Propagate2BodiesProxyAsTheFirstCallReturnsNaN)
{
    GTEST_FLAG_SET(death_test_style, "threadsafe");
    EXPECT_EXIT(
        {
            const auto res = Propagate2BodiesProxy(TwoBodyState(7.0e6, 0.0, 0.0), EarthGm, 60.0);
            const std::string message = GetLastErrorProxy();
            std::exit(IsNaN(res) && message == "SPICE(ZEROVELOCITY)" ? 0 : 2);
        },
        ::testing::ExitedWithCode(0), "");
}

TEST(API, ConvertStateVectorToConicOrbitalElementProxyAsTheFirstCallReturnsNaN)
{
    GTEST_FLAG_SET(death_test_style, "threadsafe");
    EXPECT_EXIT(
        {
            const auto res = ConvertStateVectorToConicOrbitalElementProxy(TwoBodyState(7.0e6, 0.0, 7.5e3), 0.0);
            const std::string message = GetLastErrorProxy();
            std::exit(IsNaN(res) && message.find("non-positive gravitational parameter") != std::string::npos ? 0 : 2);
        },
        ::testing::ExitedWithCode(0), "");
}

// #714: TransformFrameProxy did not check SPICE after sxform_c: the unwritten matrix went on to the quaternion and xf2rav_c,
// then SPICE was reset without its message and the zero quaternion returned, so that the .NET layer could only name a
// cause of its own. It now returns a NaN rotation and angular velocity with SPICE's message. The references are SPICE's
// messages: SPICE(UNKNOWNFRAME) of a frame name SPICE does not know (FRAMEX), SPICE(FRAMEDATANOTFOUND) of ITRF93 outside the
// coverage of earth_latest_high_prec.bpc (PCKMAT)
namespace
{
    void ExpectTransformationFails(const char *from, const char *to, double epoch, const std::string &text)
    {
        IO::Astrodynamics::API::DTO::FrameTransformationDTO res;
        EXPECT_NO_THROW(res = TransformFrameProxy(from, to, epoch));
        std::cout << "MESSAGE #714 TransformFrameProxy from " << from << " to " << to << ": " << GetLastErrorProxy() << std::endl;
        ExpectFailureReported(text);
        EXPECT_TRUE(std::isnan(res.Rotation.w));
        EXPECT_TRUE(std::isnan(res.Rotation.x));
        EXPECT_TRUE(std::isnan(res.Rotation.y));
        EXPECT_TRUE(std::isnan(res.Rotation.z));
        EXPECT_TRUE(std::isnan(res.AngularVelocity.x));
        EXPECT_TRUE(std::isnan(res.AngularVelocity.y));
        EXPECT_TRUE(std::isnan(res.AngularVelocity.z));
    }
}

TEST(API, TransformFrameProxyOfAnUnknownFrameReturnsNaNWithSpicesMessage)
{
    ExpectTransformationFails("J2000", "NOT_A_FRAME", 0.0, "The frame NOT_A_FRAME was not recognized as a known reference frame.");
}

TEST(API, TransformFrameProxyOutsideTheCoverageOfAPckReturnsNaNWithSpicesMessage)
{
    ExpectTransformationFails("J2000", "ITRF93", 6.3e9, "PCK data required to compute the orientation of the body-fixed frame ITRF93");
}

// #714: ReadOrientationProxy fell back to ckgp_c only when ckgpav_c failed, but ckgpav_c skips a segment without angular
// velocity and returns found = false with no error (ckgpav_c.c, Restrictions 1: "Segments containing only pointing data will
// be skipped over"), so that a CK written without rates (a type-1 CK, a type-2 or type-3 CK with avflag false) gave "No
// orientation found". The proxy now reads such a record through ckgp_c, with a zero angular velocity. A type-3 CK written by
// ckw03_c without rates: 11 records 100 s apart, a rotation about z at 1e-3 rad/s (C-matrix of the SPICE quaternion
// (cos(wt/2), 0, 0, sin(wt/2))), the clock of the native spacecraft; the references are ckgp_c at each epoch and the closed
// form. The CSPICE writers are not exported by the Windows DLL
#if !defined(_WIN32)
namespace
{
    // The angle of the rotation between two quaternions of the library, rad (the sign of a quaternion is free)
    double AngleBetween(const IO::Astrodynamics::Math::Quaternion &a, const IO::Astrodynamics::Math::Quaternion &b)
    {
        const auto d = a.Conjugate() * b;
        const double v = std::sqrt(d.GetQ1() * d.GetQ1() + d.GetQ2() * d.GetQ2() + d.GetQ3() * d.GetQ3());
        return 2.0 * std::atan2(v, std::abs(d.GetQ0()));
    }

    IO::Astrodynamics::Math::Quaternion QuaternionOf(SpiceDouble cmat[3][3])
    {
        IO::Astrodynamics::Math::Matrix mat(cmat);
        return IO::Astrodynamics::Math::Quaternion(mat);
    }
}

// Twice the worst over Linux x64 and macOS arm64 of the angles between a record and ckgp_c (0 rad on both) and the closed
// form (1.110e-16 rad on both, the MEASURE line; CI run 43974478027, 2026-11-16), rounded up at the second digit; the test
// does not run on Windows (ckw03_c is not exported by the DLL)
constexpr double CkWithoutRatesAngleLimit = 2.3e-16;

TEST(API, ReadOrientationProxyOfACkWithoutAngularVelocityReadsThePointing)
{
    constexpr int spacecraftId = -1999715;
    constexpr double rate = 1.0e-3;
    auto folder = FreshFolder("ioa_714_cpp_ck_without_rates");
    {
        const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
        std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbit = std::make_unique<
            IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                               IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                               IO::Astrodynamics::Time::TDB(0.0s),
                                                               IO::Astrodynamics::Frames::InertialFrames::ICRF());
        IO::Astrodynamics::Body::Spacecraft::Spacecraft spacecraft(spacecraftId, "IOA714CK", 1000.0, 3000.0, folder.string(),
                                                                   std::move(orbit));
        const auto ck = folder / "norates.bc";
        SpiceDouble sclk[11], quats[11][4], avvs[11][3]{};
        for (int i = 0; i < 11; ++i)
        {
            sce2c_c(spacecraftId, 100.0 * i, &sclk[i]);
            const double angle = rate * 100.0 * i;
            quats[i][0] = std::cos(angle / 2.0);
            quats[i][1] = 0.0;
            quats[i][2] = 0.0;
            quats[i][3] = std::sin(angle / 2.0);
        }
        SpiceInt handle{};
        ckopn_c(ck.string().c_str(), "IOA714", 0, &handle);
        ckw03_c(handle, sclk[0], sclk[10], spacecraftId * 1000, "J2000", SPICEFALSE, "NO RATES", 11, sclk, quats, avvs, 1, sclk);
        ckcls_c(handle);
        ASSERT_FALSE(TakePendingSpiceError());
        ASSERT_TRUE(LoadKernelsProxy(ck.string().c_str())) << GetLastErrorProxy();

        IO::Astrodynamics::API::DTO::WindowDTO window{};
        window.start = 0.0;
        window.end = 1000.0;
        IO::Astrodynamics::API::DTO::StateOrientationDTO so[11];
        bool res{false};
        EXPECT_NO_THROW(res = ReadOrientationOverWindow(window, spacecraftId, 1.0, "J2000", 100.0, so));
        EXPECT_TRUE(res) << GetLastErrorProxy();
        EXPECT_STREQ("", GetLastErrorProxy());
        double worstSpice{}, worstClosedForm{};
        for (int i = 0; i < 11 && res; ++i)
        {
            const IO::Astrodynamics::Math::Quaternion record(so[i].orientation.w, so[i].orientation.x, so[i].orientation.y,
                                                             so[i].orientation.z);
            SpiceDouble cmat[3][3]{}, clkout{};
            SpiceBoolean found{SPICEFALSE};
            ckgp_c(spacecraftId * 1000, sclk[i], 0.0, "J2000", cmat, &clkout, &found);
            ASSERT_TRUE(found);
            const double angle = rate * 100.0 * i;
            SpiceDouble closedForm[3][3]{{std::cos(angle), -std::sin(angle), 0.0}, {std::sin(angle), std::cos(angle), 0.0}, {0.0, 0.0, 1.0}};
            worstSpice = std::max(worstSpice, AngleBetween(record, QuaternionOf(cmat)));
            worstClosedForm = std::max(worstClosedForm, AngleBetween(record, QuaternionOf(closedForm)));
            EXPECT_NEAR(100.0 * i, so[i].epoch, 1.0e-3);
            EXPECT_EQ(0.0, so[i].angularVelocity.x);
            EXPECT_EQ(0.0, so[i].angularVelocity.y);
            EXPECT_EQ(0.0, so[i].angularVelocity.z);
            EXPECT_STREQ("J2000", so[i].frame);
        }
        std::printf("MEASURE #714 CK without rates: worst angle to ckgp_c %.3E rad, to the closed form %.3E rad\n", worstSpice,
                    worstClosedForm);
        EXPECT_LE(worstSpice, CkWithoutRatesAngleLimit);
        EXPECT_LE(worstClosedForm, CkWithoutRatesAngleLimit);
        EXPECT_FALSE(TakePendingSpiceError());
        EXPECT_TRUE(UnloadKernelsProxy(ck.string().c_str())) << GetLastErrorProxy();
    }
    std::filesystem::remove_all(folder);
}
#endif

// #724: since #714, ReadOrientationProxy read ckgpav_c and fell back to ckgp_c when ckgpav_c found nothing. ckgpav_c skips
// a segment without angular velocity (ckbsr.c: with needav, a segment whose descriptor's ICD(4) is 0 is not a candidate),
// so that where a higher-priority segment without rates and a lower-priority one with rates cover the same epoch, the
// proxy returned the lower-priority segment's pointing and rates, where ckgp_c returns the higher-priority one. The read
// now follows ckgp_c's segment: its pointing with ckgpav_c's rate when that segment has angular velocity (ckgpav_c then
// finds the same segment), with a zero angular velocity when it has none (decided by S. Guillet, 2026-11-18). Two type-3
// CKs written by ckw03_c: with rates, a rotation about z at 1e-3 rad/s every 100 s over [0, 1000] s TDB; without rates, a
// rotation about x at 2e-3 rad/s every 50 s over [300, 700] s (the SPICE quaternions (cos(wt/2), sin(wt/2) a)). Loaded
// in either order, each record is ckgp_c's C-matrix and epoch (the epochs 299.5 s and 700.5 s, within the 1 s tolerance
// of the segment without rates, take its records at 300 s and 700 s, as ckgp_c does), the closed form of the segment
// ckgp_c reads, and the angular velocity of that segment, zero without rates. The CSPICE writers are not exported by the
// Windows DLL
#if !defined(_WIN32)
// Twice the worst over Linux x64 and macOS arm64 of the angles between a record and ckgp_c (0 rad) and the closed form
// (3.331e-16 rad on both, the reads after a search with angular velocity below included; the MEASURE lines of the
// build-native jobs of CI run 44395076184, 2026-11-18), rounded up at the second digit (the test does not run on Windows:
// ckw03_c is not exported by the DLL)
constexpr double CkPriorityAngleLimit = 6.7e-16;

namespace
{
    // A type-3 CK of records at the epochs 'times' (TDB seconds), its interpolation intervals starting at 'starts', a
    // rotation about 'axis' at 'rate' rad/s, with or without its angular velocity
    void WriteRotationCk(const std::filesystem::path &ck, int spacecraftId, const std::vector<double> &times,
                         const std::vector<double> &starts, const std::array<double, 3> &axis, double rate, bool withRates)
    {
        const int records = static_cast<int>(times.size());
        std::vector<SpiceDouble> sclk(records), quats(4 * records), avvs(3 * records), intervals(starts.size());
        for (int i = 0; i < records; ++i)
        {
            const double t = times[i];
            sce2c_c(spacecraftId, t, &sclk[i]);
            const double angle = rate * t;
            quats[4 * i] = std::cos(angle / 2.0);
            for (int k = 0; k < 3; ++k)
            {
                quats[4 * i + 1 + k] = std::sin(angle / 2.0) * axis[k];
                avvs[3 * i + k] = rate * axis[k];
            }
        }
        for (size_t i = 0; i < starts.size(); ++i)
        {
            sce2c_c(spacecraftId, starts[i], &intervals[i]);
        }
        SpiceInt handle{};
        ckopn_c(ck.string().c_str(), "IOA724", 0, &handle);
        ckw03_c(handle, sclk.front(), sclk.back(), spacecraftId * 1000, "J2000", withRates ? SPICETRUE : SPICEFALSE,
                withRates ? "RATES" : "NO RATES", records, sclk.data(), reinterpret_cast<SpiceDouble (*)[4]>(quats.data()),
                reinterpret_cast<SpiceDouble (*)[3]>(avvs.data()), static_cast<SpiceInt>(intervals.size()), intervals.data());
        ckcls_c(handle);
    }

    // A type-3 CK of 'records' records 'step' seconds apart from 'start', one interpolation interval
    void WriteRotationCk(const std::filesystem::path &ck, int spacecraftId, double start, double step, int records,
                         const std::array<double, 3> &axis, double rate, bool withRates)
    {
        std::vector<double> times(records);
        for (int i = 0; i < records; ++i)
        {
            times[i] = start + step * i;
        }
        WriteRotationCk(ck, spacecraftId, times, {start}, axis, rate, withRates);
    }

    // The rotation matrix of the angle 'angle' about the axis z (axis 3) or x (axis 1), the closed form of a record
    IO::Astrodynamics::Math::Quaternion ClosedFormRotation(int axis, double angle)
    {
        const double c = std::cos(angle), s = std::sin(angle);
        SpiceDouble m[3][3]{};
        if (axis == 3)
        {
            SpiceDouble z[3][3]{{c, -s, 0.0}, {s, c, 0.0}, {0.0, 0.0, 1.0}};
            std::memcpy(m, z, sizeof m);
        }
        else
        {
            SpiceDouble x[3][3]{{1.0, 0.0, 0.0}, {0.0, c, -s}, {0.0, s, c}};
            std::memcpy(m, x, sizeof m);
        }
        return QuaternionOf(m);
    }

    void ExpectCkPriorityFollowsCkgp(int spacecraftId, bool withoutRatesLoadedLast)
    {
        constexpr double zRate = 1.0e-3;
        constexpr double xRate = 2.0e-3;
        auto folder = FreshFolder("ioa_724_cpp_ck_priority_" + std::to_string(-spacecraftId));
        {
            const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
            std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbit = std::make_unique<
                IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                                   IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                                   IO::Astrodynamics::Time::TDB(0.0s),
                                                                   IO::Astrodynamics::Frames::InertialFrames::ICRF());
            IO::Astrodynamics::Body::Spacecraft::Spacecraft spacecraft(spacecraftId, "IOA724CK" + std::to_string(-spacecraftId), 1000.0,
                                                                       3000.0, folder.string(), std::move(orbit));
            const auto rates = folder / "rates.bc";
            const auto noRates = folder / "norates.bc";
            WriteRotationCk(rates, spacecraftId, 0.0, 100.0, 11, {0.0, 0.0, 1.0}, zRate, true);
            WriteRotationCk(noRates, spacecraftId, 300.0, 50.0, 9, {1.0, 0.0, 0.0}, xRate, false);
            ASSERT_FALSE(TakePendingSpiceError());
            const auto &first = withoutRatesLoadedLast ? rates : noRates;
            const auto &last = withoutRatesLoadedLast ? noRates : rates;
            ASSERT_TRUE(LoadKernelsProxy(first.string().c_str())) << GetLastErrorProxy();
            ASSERT_TRUE(LoadKernelsProxy(last.string().c_str())) << GetLastErrorProxy();

            std::vector<double> epochs;
            for (int i = 0; i <= 20; ++i)
            {
                epochs.push_back(50.0 * i);
            }
            epochs.push_back(299.5);
            epochs.push_back(700.5);
            std::vector<IO::Astrodynamics::API::DTO::StateOrientationDTO> so(epochs.size());
            bool res{false};
            EXPECT_NO_THROW(res = ReadOrientationProxy(epochs.data(), static_cast<int>(epochs.size()), spacecraftId, 1.0, "J2000", so.data()));
            EXPECT_TRUE(res) << GetLastErrorProxy();
            double worstSpice{}, worstClosedForm{}, worstEpoch{};
            int recordsWithoutRates{};
            for (size_t i = 0; i < epochs.size() && res; ++i)
            {
                const IO::Astrodynamics::Math::Quaternion record(so[i].orientation.w, so[i].orientation.x, so[i].orientation.y,
                                                                 so[i].orientation.z);
                SpiceDouble sclk{}, sclkTolerance{}, cmat[3][3]{}, clkout{}, et{};
                SpiceBoolean found{SPICEFALSE};
                sce2c_c(spacecraftId, epochs[i], &sclk);
                sce2c_c(spacecraftId, epochs[i] + 1.0, &sclkTolerance);
                ckgp_c(spacecraftId * 1000, sclk, sclkTolerance - sclk, "J2000", cmat, &clkout, &found);
                ASSERT_TRUE(found);
                sct2e_c(spacecraftId, clkout, &et);
                // The segment ckgp_c reads: the one without rates, loaded last, over [300, 700] s within the tolerance
                const bool readsNoRates = withoutRatesLoadedLast && epochs[i] >= 299.0 && epochs[i] <= 701.0;
                recordsWithoutRates += readsNoRates ? 1 : 0;
                worstSpice = std::max(worstSpice, AngleBetween(record, QuaternionOf(cmat)));
                worstClosedForm = std::max(worstClosedForm, AngleBetween(record, readsNoRates ? ClosedFormRotation(1, xRate * et)
                                                                                              : ClosedFormRotation(3, zRate * et)));
                worstEpoch = std::max(worstEpoch, std::abs(so[i].epoch - et));
                EXPECT_EQ(0.0, so[i].angularVelocity.x) << epochs[i];
                EXPECT_EQ(0.0, so[i].angularVelocity.y) << epochs[i];
                EXPECT_NEAR(readsNoRates ? 0.0 : zRate, so[i].angularVelocity.z, 1.0e-18) << epochs[i];
                EXPECT_STREQ("J2000", so[i].frame);
            }
            EXPECT_EQ(withoutRatesLoadedLast ? 11 : 0, recordsWithoutRates);
            std::printf("MEASURE #724 CK priority (%s loaded last): worst angle to ckgp_c %.3E rad, to the closed form %.3E rad, "
                        "worst epoch to ckgp_c %.3E s\n", withoutRatesLoadedLast ? "without rates" : "with rates", worstSpice,
                        worstClosedForm, worstEpoch);
            EXPECT_LE(worstSpice, CkPriorityAngleLimit);
            EXPECT_LE(worstClosedForm, CkPriorityAngleLimit);
            EXPECT_EQ(0.0, worstEpoch);
            EXPECT_FALSE(TakePendingSpiceError());
            EXPECT_TRUE(UnloadKernelsProxy(last.string().c_str())) << GetLastErrorProxy();
            EXPECT_TRUE(UnloadKernelsProxy(first.string().c_str())) << GetLastErrorProxy();
        }
        std::filesystem::remove_all(folder);
    }
}

TEST(API, ReadOrientationProxyReadsAHigherPrioritySegmentWithoutAngularVelocity)
{
    ExpectCkPriorityFollowsCkgp(-1999741, true);
}

TEST(API, ReadOrientationProxyReadsAHigherPrioritySegmentWithAngularVelocity)
{
    ExpectCkPriorityFollowsCkgp(-1999742, false);
}

// Review of #724: CSPICE keeps, per instrument, the segment of its last search and the interval over which that segment has
// the highest priority (ckbsr.c, the re-use interval), and a search with angular velocity (ckgpav_c, or sxform_c through
// ckfxfm) that skips a higher-priority segment without rates does not shrink that interval by it, so that the next search
// without angular velocity, the proxy's search of the segment ckgp_c reads, returned the lower-priority segment with rates
// there. The proxy now voids that interval before its search, so that each read follows the priority of a search made in
// a fresh process (decided by S. Guillet, 2026-11-18). Three cases, the CK with rates of the tests above loaded first:
//   - in one call: a CK without rates of two interpolation intervals, [300, 400] s and [600, 700] s, loaded last; the
//     epochs of its gap, 450 to 550 s, are read from the CK with rates by ckgpav_c, then 600 to 700 s from the CK without
//     rates (before: the CK with rates);
//   - after a ckgpav_c at 500 s, the CK without rates over [300, 700] s loaded last: the read at 500 s;
//   - after a TransformFrameProxy from J2000 to the spacecraft's CK frame at 500 s (sxform_c): the read at 650 s.
// References: ckgp_c at each epoch with the CKs loaded again before the read (a search state of its own, as in a fresh
// process), and the closed form of the segment it reads
namespace
{
    struct CkPriorityRead
    {
        double worstSpice{}, worstClosedForm{};
        int recordsWithoutRates{};
    };

    // The records of ReadOrientationProxy at 'epochs' against ckgp_c, read with 'first' and 'last' loaded again, and the
    // closed form: about x at 2e-3 rad/s where readsNoRates(et), about z at 1e-3 rad/s otherwise
    void CompareCkPriorityReads(int spacecraftId, const std::vector<double> &epochs,
                                const std::vector<IO::Astrodynamics::API::DTO::StateOrientationDTO> &so,
                                const std::filesystem::path &first, const std::filesystem::path &last,
                                const std::function<bool(double)> &readsNoRates, CkPriorityRead &read)
    {
        for (size_t i = 0; i < epochs.size(); ++i)
        {
            ASSERT_TRUE(UnloadKernelsProxy(last.string().c_str())) << GetLastErrorProxy();
            ASSERT_TRUE(UnloadKernelsProxy(first.string().c_str())) << GetLastErrorProxy();
            ASSERT_TRUE(LoadKernelsProxy(first.string().c_str())) << GetLastErrorProxy();
            ASSERT_TRUE(LoadKernelsProxy(last.string().c_str())) << GetLastErrorProxy();
            SpiceDouble sclk{}, sclkTolerance{}, cmat[3][3]{}, clkout{}, et{};
            SpiceBoolean found{SPICEFALSE};
            sce2c_c(spacecraftId, epochs[i], &sclk);
            sce2c_c(spacecraftId, epochs[i] + 1.0, &sclkTolerance);
            ckgp_c(spacecraftId * 1000, sclk, sclkTolerance - sclk, "J2000", cmat, &clkout, &found);
            ASSERT_TRUE(found);
            sct2e_c(spacecraftId, clkout, &et);
            const IO::Astrodynamics::Math::Quaternion record(so[i].orientation.w, so[i].orientation.x, so[i].orientation.y,
                                                             so[i].orientation.z);
            const bool noRates = readsNoRates(et);
            read.recordsWithoutRates += noRates ? 1 : 0;
            read.worstSpice = std::max(read.worstSpice, AngleBetween(record, QuaternionOf(cmat)));
            read.worstClosedForm = std::max(read.worstClosedForm, AngleBetween(record, noRates ? ClosedFormRotation(1, 2.0e-3 * et)
                                                                                            : ClosedFormRotation(3, 1.0e-3 * et)));
            EXPECT_EQ(et, so[i].epoch) << epochs[i];
            EXPECT_EQ(0.0, so[i].angularVelocity.x) << epochs[i];
            EXPECT_EQ(0.0, so[i].angularVelocity.y) << epochs[i];
            EXPECT_NEAR(noRates ? 0.0 : 1.0e-3, so[i].angularVelocity.z, 1.0e-18) << epochs[i];
        }
    }

    bool ReadOrientations(const std::vector<double> &epochs, int spacecraftId,
                          std::vector<IO::Astrodynamics::API::DTO::StateOrientationDTO> &so)
    {
        so.assign(epochs.size(), {});
        return ReadOrientationProxy(epochs.data(), static_cast<int>(epochs.size()), spacecraftId, 1.0, "J2000", so.data());
    }

    std::unique_ptr<IO::Astrodynamics::Body::Spacecraft::Spacecraft> CkPrioritySpacecraft(int spacecraftId, const std::filesystem::path &folder)
    {
        const auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
        std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbit = std::make_unique<
            IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                               IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                               IO::Astrodynamics::Time::TDB(0.0s),
                                                               IO::Astrodynamics::Frames::InertialFrames::ICRF());
        return std::make_unique<IO::Astrodynamics::Body::Spacecraft::Spacecraft>(spacecraftId, "IOA724CK" + std::to_string(-spacecraftId),
                                                                                 1000.0, 3000.0, folder.string(), std::move(orbit));
    }
}

TEST(API, ReadOrientationProxyFollowsTheSegmentPriorityAfterAReadOfALowerPrioritySegment)
{
    constexpr int spacecraftId = -1999743;
    auto folder = FreshFolder("ioa_724_cpp_ck_priority_gap");
    {
        const auto spacecraft = CkPrioritySpacecraft(spacecraftId, folder);
        const auto rates = folder / "rates.bc";
        const auto gap = folder / "gap.bc";
        WriteRotationCk(rates, spacecraftId, 0.0, 100.0, 11, {0.0, 0.0, 1.0}, 1.0e-3, true);
        WriteRotationCk(gap, spacecraftId, {300.0, 350.0, 400.0, 600.0, 650.0, 700.0}, {300.0, 600.0}, {1.0, 0.0, 0.0}, 2.0e-3, false);
        ASSERT_FALSE(TakePendingSpiceError());
        ASSERT_TRUE(LoadKernelsProxy(rates.string().c_str())) << GetLastErrorProxy();
        ASSERT_TRUE(LoadKernelsProxy(gap.string().c_str())) << GetLastErrorProxy();
        std::vector<double> epochs;
        for (int i = 0; i <= 20; ++i)
        {
            epochs.push_back(50.0 * i);
        }
        std::vector<IO::Astrodynamics::API::DTO::StateOrientationDTO> so;
        ASSERT_TRUE(ReadOrientations(epochs, spacecraftId, so)) << GetLastErrorProxy();
        const auto readsGap = [](double et) { return (et >= 300.0 && et <= 400.0) || (et >= 600.0 && et <= 700.0); };
        CkPriorityRead read;
        CompareCkPriorityReads(spacecraftId, epochs, so, rates, gap, readsGap, read);
        EXPECT_EQ(6, read.recordsWithoutRates);
        std::printf("MEASURE #724 CK priority after a read of a lower-priority segment: worst angle to ckgp_c %.3E rad, to the "
                    "closed form %.3E rad\n", read.worstSpice, read.worstClosedForm);
        EXPECT_LE(read.worstSpice, CkPriorityAngleLimit);
        EXPECT_LE(read.worstClosedForm, CkPriorityAngleLimit);
        EXPECT_FALSE(TakePendingSpiceError());
        EXPECT_TRUE(UnloadKernelsProxy(gap.string().c_str())) << GetLastErrorProxy();
        EXPECT_TRUE(UnloadKernelsProxy(rates.string().c_str())) << GetLastErrorProxy();
    }
    std::filesystem::remove_all(folder);
}

TEST(API, ReadOrientationProxyFollowsTheSegmentPriorityAfterASearchWithAngularVelocity)
{
    constexpr int spacecraftId = -1999744;
    auto folder = FreshFolder("ioa_724_cpp_ck_priority_prior");
    {
        const auto spacecraft = CkPrioritySpacecraft(spacecraftId, folder);
        const auto rates = folder / "rates.bc";
        const auto noRates = folder / "norates.bc";
        WriteRotationCk(rates, spacecraftId, 0.0, 100.0, 11, {0.0, 0.0, 1.0}, 1.0e-3, true);
        WriteRotationCk(noRates, spacecraftId, 300.0, 50.0, 9, {1.0, 0.0, 0.0}, 2.0e-3, false);
        ASSERT_FALSE(TakePendingSpiceError());
        ASSERT_TRUE(LoadKernelsProxy(rates.string().c_str())) << GetLastErrorProxy();
        ASSERT_TRUE(LoadKernelsProxy(noRates.string().c_str())) << GetLastErrorProxy();
        const auto readsNoRates = [](double et) { return et >= 300.0 && et <= 700.0; };
        CkPriorityRead read;

        // ckgpav_c at 500 s reads the CK with rates
        SpiceDouble sclk{}, cmat[3][3]{}, av[3]{}, clkout{};
        SpiceBoolean found{SPICEFALSE};
        sce2c_c(spacecraftId, 500.0, &sclk);
        ckgpav_c(spacecraftId * 1000, sclk, 65536.0, "J2000", cmat, av, &clkout, &found);
        ASSERT_TRUE(found);
        ASSERT_EQ(1.0e-3, av[2]);
        std::vector<IO::Astrodynamics::API::DTO::StateOrientationDTO> so;
        ASSERT_TRUE(ReadOrientations({500.0}, spacecraftId, so)) << GetLastErrorProxy();
        CompareCkPriorityReads(spacecraftId, {500.0}, so, rates, noRates, readsNoRates, read);

        // sxform_c from J2000 to the spacecraft's CK frame at 500 s reads the CK with rates
        SpiceChar frame[33]{};
        frmnam_c(spacecraftId * 1000, sizeof frame, frame);
        ASSERT_STRNE("", frame);
        const auto transformation = TransformFrameProxy("J2000", frame, 500.0);
        ASSERT_FALSE(std::isnan(transformation.Rotation.w)) << GetLastErrorProxy();
        ASSERT_NEAR(1.0e-3, std::hypot(transformation.AngularVelocity.x, transformation.AngularVelocity.y,
                                       transformation.AngularVelocity.z), 1.0e-15);
        ASSERT_TRUE(ReadOrientations({650.0}, spacecraftId, so)) << GetLastErrorProxy();
        CompareCkPriorityReads(spacecraftId, {650.0}, so, rates, noRates, readsNoRates, read);

        EXPECT_EQ(2, read.recordsWithoutRates);
        std::printf("MEASURE #724 CK priority after a search with angular velocity: worst angle to ckgp_c %.3E rad, to the "
                    "closed form %.3E rad\n", read.worstSpice, read.worstClosedForm);
        EXPECT_LE(read.worstSpice, CkPriorityAngleLimit);
        EXPECT_LE(read.worstClosedForm, CkPriorityAngleLimit);
        EXPECT_FALSE(TakePendingSpiceError());
        EXPECT_TRUE(UnloadKernelsProxy(noRates.string().c_str())) << GetLastErrorProxy();
        EXPECT_TRUE(UnloadKernelsProxy(rates.string().c_str())) << GetLastErrorProxy();
    }
    std::filesystem::remove_all(folder);
}
#endif

// A file that begins with the ID word of a binary kernel but is shorter than its file record (1024 bytes) is refused
// before CSPICE reads it (#941, decided by S. Guillet, 2026-12-08): GETFAT, after its failed read of the identity of such a
// DAF, opens and closes a Fortran unit it never set, which could close the unit of another loaded kernel for good. The
// refusal is the native layer's, not SPICE's (no short message); nothing is loaded; the loaded kernels still read; a text
// kernel shorter than a record, and a binary kernel of a whole record, are handed to SPICE as before
TEST(API, LoadKernelsProxyRefusesABinaryKernelShorterThanItsFileRecord)
{
    auto folder = FreshFolder("ioa_941_cpp_truncated");
    const auto source = std::filesystem::path(SolarSystemKernelPath) / "de440s.bsp";
    std::ifstream input(source, std::ios::binary);
    std::vector<char> head(1024);
    input.read(head.data(), static_cast<std::streamsize>(head.size()));
    ASSERT_EQ(1024, input.gcount());

    const auto read = [](double epoch, int target)
    {
        return ReadEphemerisAtGivenEpochProxy(epoch, 399, target, "J2000", "NONE");
    };
    const auto before = read(1.0e8, 394);
    ASSERT_FALSE(std::isnan(before.position.x)) << GetLastErrorProxy();

    const auto write = [&](const std::string &name, const std::string &word, std::size_t size)
    {
        auto file = folder / name;
        std::ofstream output(file, std::ios::binary);
        std::vector<char> bytes(head.begin(), head.begin() + static_cast<std::ptrdiff_t>(size));
        std::copy(word.begin(), word.end(), bytes.begin());
        output.write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
        return file;
    };
    const std::vector<std::pair<std::filesystem::path, std::string>> refused{
        {write("short100.bsp", "DAF/SPK ", 100), "DAF/SPK"}, {write("truncated.bsp", "DAF/SPK ", 700), "DAF/SPK"},
        {write("short1023.bsp", "DAF/SPK ", 1023), "DAF/SPK"}, {write("pck700.bpc", "DAF/PCK ", 700), "DAF/PCK"},
        {write("naif700.bsp", "NAIF/DAF", 700), "NAIF/DAF"}, {write("ek700.bes", "DAS/EK  ", 700), "DAS/EK"},
        {write("dsk700.bds", "DAS/DSK ", 700), "DAS/DSK"}, {write("nip700.bsp", "NAIF/NIP", 700), "NAIF/NIP"}
    };
    for (const auto &[file, word]: refused)
    {
        EXPECT_FALSE(LoadKernelsProxy(file.string().c_str())) << file;
        const std::string message = GetLastErrorProxy();
        EXPECT_NE(std::string::npos, message.find("fewer than its file record of 1024 bytes")) << message;
        EXPECT_NE(std::string::npos, message.find("The file " + file.string() + " begins with the ID word '" + word + "'"))
            << message;
        EXPECT_STREQ("", GetLastErrorShortProxy());
        bool held{};
        ASSERT_TRUE(KernelHeldProxy(file.string().c_str(), &held));
        EXPECT_FALSE(held) << file;
    }

    // A file the process cannot open for reading, of any size, takes the same path in CSPICE (measured with mode 000 and
    // the capabilities that bypass it dropped): it is refused too. A process that reads it whatever its mode (root on
    // Linux, Windows, where no permission set here denies the owner's read) cannot test it
    const auto unreadable = folder / "unreadable.bsp";
    std::filesystem::copy_file(source, unreadable);
    std::filesystem::permissions(unreadable, std::filesystem::perms::none);
    if (std::ifstream(unreadable, std::ios::binary))
    {
        std::cout << "MEASURE #941 the process reads a file of mode 000: the refusal of an unreadable file is not tested here"
                  << std::endl;
    }
    else
    {
        EXPECT_FALSE(LoadKernelsProxy(unreadable.string().c_str()));
        const std::string message = GetLastErrorProxy();
        EXPECT_NE(std::string::npos, message.find("The file " + unreadable.string() + " cannot be opened for reading")) << message;
        EXPECT_STREQ("", GetLastErrorShortProxy());
    }
    std::filesystem::permissions(unreadable, std::filesystem::perms::owner_all);
    std::filesystem::remove(unreadable);

    // A directory that holds one is refused too, by the same message
    EXPECT_FALSE(LoadKernelsProxy(folder.string().c_str()));
    EXPECT_NE(std::string::npos, std::string(GetLastErrorProxy()).find("fewer than its file record")) << GetLastErrorProxy();
    std::filesystem::remove_all(folder);
    folder = FreshFolder("ioa_941_cpp_truncated");

    // A whole record of an SPK, and a text kernel shorter than a record, reach SPICE as before
    const auto record = write("record.bsp", "DAF/SPK ", 1024);
    EXPECT_TRUE(LoadKernelsProxy(record.string().c_str())) << GetLastErrorProxy();
    EXPECT_TRUE(UnloadKernelsProxy(record.string().c_str())) << GetLastErrorProxy();
    const auto text = folder / "short.tk";
    std::ofstream(text.string()) << "KPL/PCK\n\\begindata\nIOA_941_SHORT = 1\n\\begintext\n";
    ASSERT_LT(std::filesystem::file_size(text), 1024u);
    EXPECT_TRUE(LoadKernelsProxy(text.string().c_str())) << GetLastErrorProxy();
    EXPECT_TRUE(UnloadKernelsProxy(text.string().c_str())) << GetLastErrorProxy();

    // The loaded kernels still read, at epochs not read before (no DAF record buffered)
    for (const int target: {301, 391, 392, 394, 395})
    {
        const auto after = read(2.3e8, target);
        EXPECT_FALSE(std::isnan(after.position.x)) << target << ": " << GetLastErrorProxy();
    }
    const auto again = read(1.0e8, 394);
    EXPECT_EQ(before.position.x, again.position.x);
    std::filesystem::remove_all(folder);
}

// The SPK and CK writers loaded an existing target before replacing it (EphemerisKernel, OrientationKernel), so a target
// truncated below its file record, left by an interrupted write, took the path of #941 in CSPICE and the write failed with
// SPICE's error: such a target is now replaced without being loaded, and the new file reads
TEST(API, WritersReplaceATargetShorterThanItsFileRecord)
{
    auto folder = FreshFolder("ioa_941_cpp_writers");
    const auto truncate = [&](const std::filesystem::path &file, const std::string &word)
    {
        std::vector<char> bytes(700, '\0');
        std::copy(word.begin(), word.end(), bytes.begin());
        std::ofstream(file, std::ios::binary).write(bytes.data(), static_cast<std::streamsize>(bytes.size()));
    };

    const auto spk = folder / "truncated.bsp";
    truncate(spk, "DAF/SPK ");
    IO::Astrodynamics::API::DTO::StateVectorDTO sv[3];
    for (int i = 0; i < 3; ++i)
    {
        sv[i].position = {6800000.0 + i, 0.0, 0.0};
        sv[i].velocity = {0.0, 8000.0, 0.0};
        sv[i].epoch = i;
        sv[i].centerOfMotionId = 399;
        sv[i].SetFrame("J2000");
    }
    EXPECT_TRUE(WriteEphemerisProxy(spk.string().c_str(), -1999941, sv, 3)) << GetLastErrorProxy();
    EXPECT_GE(std::filesystem::file_size(spk), 1024u);
    ASSERT_TRUE(LoadKernelsProxy(spk.string().c_str())) << GetLastErrorProxy();
    const auto state = ReadEphemerisAtGivenEpochProxy(1.0, 399, -1999941, "J2000", "NONE");
    EXPECT_NEAR(6800001.0, state.position.x, 1e-6) << GetLastErrorProxy();
    EXPECT_TRUE(UnloadKernelsProxy(spk.string().c_str()));

    auto earth = std::make_shared<IO::Astrodynamics::Body::CelestialBody>(399);
    std::unique_ptr<IO::Astrodynamics::OrbitalParameters::OrbitalParameters> orbitalParams = std::make_unique<
        IO::Astrodynamics::OrbitalParameters::StateVector>(earth, IO::Astrodynamics::Math::Vector3D(6800000.0, 0.0, 0.0),
                                                           IO::Astrodynamics::Math::Vector3D(0.0, 8000.0, 0.0),
                                                           IO::Astrodynamics::Time::TDB(0.0s),
                                                           IO::Astrodynamics::Frames::InertialFrames::ICRF());
    IO::Astrodynamics::Body::Spacecraft::Spacecraft spc(-175, "SPC000", 1000.0, 3000.0, std::string(SpacecraftPath),
                                                        std::move(orbitalParams));
    IO::Astrodynamics::API::DTO::StateOrientationDTO so[3];
    for (int i = 0; i < 3; ++i)
    {
        so[i].orientation = {1.0, 0.0, 0.0, 0.0};
        so[i].angularVelocity = {0.0, 0.0, 0.0};
        so[i].epoch = i;
        so[i].SetFrame("J2000");
    }
    const auto ck = folder / "truncated.bc";
    truncate(ck, "DAF/CK  ");
    EXPECT_TRUE(WriteOrientationProxy(ck.string().c_str(), -175, so, 3)) << GetLastErrorProxy();
    EXPECT_GE(std::filesystem::file_size(ck), 1024u);
    std::filesystem::remove_all(folder);
}
