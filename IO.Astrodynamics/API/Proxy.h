/*
 Copyright (c) 2023-2024. Sylvain Guillet (sylvain.guillet@tutamail.com)
 */

#include <FrameTransformation.h>
#include <ConicOrbitalElementsDTO.h>
#include <EquinoctialElementsDTO.h>
#include <RaDecDTO.h>
#include <HorizontalDTO.h>
#include <TLEElementsDTO.h>
#include "CelestialBody.h"
#include "StateVectorDTO.h"
#include "StateOrientationDTO.h"
#include "WindowDTO.h"
#include "SiteDTO.h"

#pragma region Proxy
#ifdef __cplusplus
extern "C" {
#endif
#ifdef _WIN32
#  ifdef MODULE_API_EXPORTS
#    define MODULE_API __declspec(dllexport)
#  else
#    define MODULE_API __declspec(dllimport)
#  endif
#else
#  define MODULE_API
#endif

/**
 * Get the last error message from a failed proxy call
 * @return Error message string, or empty string if no error; every proxy that reports through it clears it when it starts
 * (#714), so the message is that of the last such call
 */
MODULE_API const char *GetLastErrorProxy();

/**
 * Get SPICE's short message of the error GetLastErrorProxy reports (R03 of #668), such as SPICE(KERNELVARNOTFOUND)
 * @return The short message, or an empty string when the last failure is not SPICE's (a C++ exception, a rule of the proxy)
 * or when there is none; cleared with GetLastErrorProxy's message
 */
MODULE_API const char *GetLastErrorShortProxy();

/**
 * Get SPICE's long message of the error GetLastErrorProxy reports (R03 of #668), without the context the proxy adds
 * @return The long message, empty when the last failure is not SPICE's, when SPICE set none (prop2b_c's errors, #714) or
 * when there is none; cleared with GetLastErrorProxy's message
 */
MODULE_API const char *GetLastErrorLongProxy();

/**
 * Get the spice version
 * @return version
 */
MODULE_API const char *GetSpiceVersionProxy();

/**
 * Write ephemeris into binary file (spk)
 * @param filePath Path to the binary file
 * @param objectId ID of the object
 * @param sv Array of state vectors
 * @param size Size of the state vector array
 * @return true if successful, false otherwise, the message in GetLastErrorProxy: fewer than three states, several frames,
 * a centre that is not a celestial body, a path the file system rejects (#706: these threw a C++ exception across P/Invoke)
 */
MODULE_API bool
WriteEphemerisProxy(const char *filePath, int objectId, IO::Astrodynamics::API::DTO::StateVectorDTO sv[100000],
                    unsigned int size);

/**
 * Write orientation into binary file (ck)
 * @param filePath Path to the binary file
 * @param objectId ID of the object
 * @param so Array of state orientations
 * @param size Size of the state orientation array
 * @return true if successful, false otherwise, the message in GetLastErrorProxy: no record, several frames, a path the file
 * system rejects (#706: these threw a C++ exception across P/Invoke, or read an empty array)
 */
MODULE_API bool WriteOrientationProxy(const char *filePath, int objectId,
                                      IO::Astrodynamics::API::DTO::StateOrientationDTO so[100000], unsigned int size);

/**
 * Read object ephemeris at given epochs (#563: before, over a window by epoch += stepSize)
 * @param epochs The epochs, TDB seconds past J2000
 * @param count The number of epochs, and of states the array holds
 * @param observerId ID of the observer
 * @param targetId ID of the target
 * @param frame Reference frame
 * @param aberration Aberration correction
 * @param stateVectors Array to store the state vectors, one per epoch; a state SPICE cannot give is NaN
 * @return true if successful, false otherwise (call GetLastErrorProxy for details: the message of the first epoch that failed)
 */
MODULE_API bool
ReadEphemerisProxy(const double *epochs, int count, int observerId, int targetId, const char *frame, const char *aberration,
                   IO::Astrodynamics::API::DTO::StateVectorDTO *stateVectors);

/**
 * Read ephemeris at a given epoch
 * @param epoch Epoch time
 * @param observerId ID of the observer
 * @param targetId ID of the target
 * @param frame Reference frame
 * @param aberration Aberration correction
 * @return State vector at the given epoch
 */
MODULE_API IO::Astrodynamics::API::DTO::StateVectorDTO ReadEphemerisAtGivenEpochProxy(
        double epoch, int observerId, int targetId, const char *frame, const char *aberration);

/**
 * Read spacecraft orientation at given epochs (#563: before, over a window by epoch += stepSize, into 10000 records)
 * @param epochs The epochs, TDB seconds past J2000
 * @param count The number of epochs, and of records the array holds
 * @param spacecraftId ID of the spacecraft
 * @param tolerance Tolerance for the search, seconds, converted to clock ticks at the first epoch
 * @param frame Reference frame
 * @param so Array to store the state orientations, one per epoch: the record of the CK segment ckgp_c reads, the one of
 * highest priority that gives a pointing within the tolerance, with ckgpav_c's angular velocity when that segment holds
 * one and a zero angular velocity when it holds none (#724, decided by S. Guillet, 2026-11-18: before, ckgpav_c, which
 * skips a segment without angular velocity, was read first, so that a lower-priority segment with rates gave the record).
 * The priority is that of a search in a fresh process: the read first voids the re-use interval CSPICE keeps for the
 * instrument (ckbsr.c), which a search with angular velocity (ckgpav_c, sxform_c) leaves unshrunk by a segment without
 * rates it skips (review of #724)
 * @return true if successful, false otherwise (call GetLastErrorProxy for details)
 */
MODULE_API bool
ReadOrientationProxy(const double *epochs, int count, int spacecraftId, double tolerance, const char *frame,
                     IO::Astrodynamics::API::DTO::StateOrientationDTO *so);

/**
 * Load kernels
 * @param path Directory path to the kernels
 * @return true if successful, false otherwise, with SPICE's message or that of a path the file system rejects in
 * GetLastErrorProxy (#706)
 */
MODULE_API bool LoadKernelsProxy(const char *path);

/**
 * Unload kernels
 * @param path Directory path to the kernels
 * @return true if successful, false otherwise, with SPICE's message or that of a path the file system rejects in
 * GetLastErrorProxy (#706)
 */
MODULE_API bool UnloadKernelsProxy(const char *path);

/**
 * Unload every load of a file a writer replaces: each name SPICE holds that resolves through it (KernelsLoader::
 * ResolvesThrough: the same name, or an absolute name whose symbolic links reach it), after the deleted binary kernels.
 * The managed writer of SPKs of the .NET layer unloads this way the file it replaces, as the native writers do (review of
 * #706: KEEPER's list, which only native code reads, is needed to find every load)
 * @param path Full path of the file
 * @return true if successful, false otherwise, with SPICE's message in GetLastErrorProxy
 */
MODULE_API bool UnloadEveryLoadProxy(const char *path);

/**
 * Whether a kernel name resolves through a file a writer replaces (KernelsLoader::ResolvesThrough), for the registry of
 * the .NET layer, which follows the names the native writers unload (review of #706); no SPICE call
 * @param name A kernel name, as the registry holds it
 * @param path Full path of the file the writer replaces
 * @return true when the name is the path, or an absolute name whose symbolic links, followed one at a time, reach its entry
 */
MODULE_API bool KernelNameResolvesThroughProxy(const char *name, const char *path);

/**
 * Whether SPICE holds a file (KernelsLoader::Holds): a name KEEPER holds, of any kind, a meta-kernel and the files it names
 * included, that resolves through it (KernelsLoader::ResolvesThrough), read only: nothing is unloaded, the deleted binary
 * kernels included. The .NET layer refuses to write a kernel over a file SPICE holds, which its registry cannot tell for
 * the files of a meta-kernel (decision 102 of #668, decided by S. Guillet, 2026-11-25)
 * @param path Full path of the file
 * @param held Receives whether SPICE holds the file
 * @return true if successful, false otherwise, with SPICE's message in GetLastErrorProxy
 */
MODULE_API bool KernelHeldProxy(const char *path, bool *held);

/**
 * Get the name SPICE gives to a frame id (frmnam_c), from its built-in frames and the loaded frame kernels
 * @param frameId Frame id
 * @param name Buffer of 33 characters that receives the name, empty when SPICE knows no frame of that id
 * @return true when SPICE knows a frame of that id, false otherwise (call GetLastErrorProxy for details)
 */
MODULE_API bool GetFrameNameProxy(int frameId, char name[33]);

/**
 * Get the NAIF identifier SPICE gives to a body name (bodn2c_c), from its built-in names and the NAIF_BODY_NAME and
 * NAIF_BODY_CODE assignments of the loaded kernels, in any case, its blanks compressed (choice 12 of #668)
 * @param name Body name
 * @param naifId Receives the identifier, 0 when SPICE knows no body of that name
 * @return true when SPICE knows a body of that name, false otherwise (call GetLastErrorProxy for details)
 */
MODULE_API bool GetNaifIdProxy(const char *name, int *naifId);

/**
 * Get the identifier, the centre and the class SPICE gives to a frame name (namfrm_c, frinfo_c), from its built-in frames
 * and the loaded frame kernels: the centre of a non-inertial output frame sets the epoch of its orientation under a light
 * time correction, as spkezr_c evaluates it (#593)
 * @param frameName Frame name
 * @param frameId Receives the frame id, 0 when SPICE knows no frame of that name
 * @param centerId Receives the NAIF id of the frame's centre, 0 when SPICE knows no frame of that name
 * @param frameClass Receives the class of the frame (1 inertial, 2 PCK, 3 CK, 4 TK, 5 dynamic, 6 switch), 0 when SPICE knows
 * no frame of that name
 * @return true when SPICE knows a frame of that name, false otherwise (call GetLastErrorProxy for details)
 */
MODULE_API bool GetFrameInfoProxy(const char *frameName, int *frameId, int *centerId, int *frameClass);

/**
 * Find time windows which satisfy distance constraint
 * @param searchWindow Time window for the search
 * @param observerId ID of the observer
 * @param targetId ID of the target
 * @param relationalOperator Relational operator for the constraint
 * @param value Value for the constraint
 * @param aberration Aberration correction
 * @param stepSize Step size for the search
 * @param windows Array to store the time windows, of capacity windows at least
 * @param capacity The number of windows the array holds; a search of more returns false (#653: every window of the native
 * cell, 10000, is returned; before, the first 1000)
 * @param count Receives the number of windows written
 * @return true if successful, false otherwise (call GetLastErrorProxy for details); the windows are then not written
 */
MODULE_API bool
FindWindowsOnDistanceConstraintProxy(IO::Astrodynamics::API::DTO::WindowDTO searchWindow, int observerId, int targetId,
                                     const char *relationalOperator, double value, const char *aberration,
                                     double stepSize, IO::Astrodynamics::API::DTO::WindowDTO *windows, int capacity, int *count);

/**
 * Find time windows which satisfy occultation constraint
 * @param searchWindow Time window for the search
 * @param observerId ID of the observer
 * @param targetId ID of the target
 * @param targetFrame Reference frame of the target
 * @param targetShape Shape of the target
 * @param frontBodyId ID of the front body
 * @param frontFrame Reference frame of the front body
 * @param frontShape Shape of the front body
 * @param occultationType Type of occultation
 * @param aberration Aberration correction
 * @param stepSize Step size for the search
 * @param windows Array to store the time windows, of capacity windows at least
 * @param capacity The number of windows the array holds; a search of more returns false (#653: every window of the native
 * cell, 10000, is returned; before, the first 1000)
 * @param count Receives the number of windows written
 * @return true if successful, false otherwise (call GetLastErrorProxy for details); the windows are then not written
 */
MODULE_API bool FindWindowsOnOccultationConstraintProxy(IO::Astrodynamics::API::DTO::WindowDTO searchWindow,
                                                        int observerId,
                                                        int targetId, const char *targetFrame,
                                                        const char *targetShape,
                                                        int frontBodyId, const char *frontFrame, const char *frontShape,
                                                        const char *occultationType,
                                                        const char *aberration, double stepSize,
                                                        IO::Astrodynamics::API::DTO::WindowDTO *windows, int capacity, int *count);

/**
 * Find time windows which satisfy coordinate constraint
 * @param searchWindow Time window for the search
 * @param observerId ID of the observer
 * @param targetId ID of the target
 * @param frame Reference frame
 * @param coordinateSystem Coordinate system
 * @param coordinate Coordinate to be constrained
 * @param relationalOperator Relational operator for the constraint
 * @param value Value for the constraint
 * @param adjustValue Adjustment value for the constraint
 * @param aberration Aberration correction
 * @param stepSize Step size for the search
 * @param windows Array to store the time windows, of capacity windows at least
 * @param capacity The number of windows the array holds; a search of more returns false (#653: every window of the native
 * cell, 10000, is returned; before, the first 1000)
 * @param count Receives the number of windows written
 * @return true if successful, false otherwise (call GetLastErrorProxy for details); the windows are then not written
 */
MODULE_API bool FindWindowsOnCoordinateConstraintProxy(IO::Astrodynamics::API::DTO::WindowDTO searchWindow,
                                                       int observerId,
                                                       int targetId, const char *frame, const char *coordinateSystem,
                                                       const char *coordinate, const char *relationalOperator,
                                                       double value, double adjustValue, const char *aberration,
                                                       double stepSize,
                                                       IO::Astrodynamics::API::DTO::WindowDTO *windows, int capacity, int *count);

/**
 * Find time windows which satisfy illumination constraint
 * @param searchWindow Time window for the search
 * @param observerId ID of the observer
 * @param illuminationSource Source of illumination
 * @param targetBody ID of the target body
 * @param fixedFrame Fixed reference frame
 * @param geodetic Geodetic coordinates
 * @param illuminationType Type of illumination
 * @param relationalOperator Relational operator for the constraint
 * @param value Value for the constraint
 * @param adjustValue Adjustment value for the constraint
 * @param aberration Aberration correction
 * @param stepSize Step size for the search
 * @param method Method for the search
 * @param windows Array to store the time windows, of capacity windows at least
 * @param capacity The number of windows the array holds; a search of more returns false (#653: every window of the native
 * cell, 10000, is returned; before, the first 1000)
 * @param count Receives the number of windows written
 * @return true if successful, false otherwise (call GetLastErrorProxy for details); the windows are then not written
 */
MODULE_API bool FindWindowsOnIlluminationConstraintProxy(IO::Astrodynamics::API::DTO::WindowDTO searchWindow,
                                                         int observerId,
                                                         const char *illuminationSource, int targetBody,
                                                         const char *fixedFrame,
                                                         IO::Astrodynamics::API::DTO::PlanetodeticDTO geodetic,
                                                         const char *illuminationType,
                                                         const char *relationalOperator, double value,
                                                         double adjustValue,
                                                         const char *aberration, double stepSize, const char *method,
                                                         IO::Astrodynamics::API::DTO::WindowDTO *windows, int capacity, int *count);

/**
 * Find time windows which satisfy in field of view constraint
 * @param searchWindow Time window for the search
 * @param observerId ID of the observer
 * @param instrumentId ID of the instrument
 * @param targetId ID of the target
 * @param targetFrame Reference frame of the target
 * @param targetShape Shape of the target
 * @param aberration Aberration correction
 * @param stepSize Step size for the search
 * @param windows Array to store the time windows, of capacity windows at least
 * @param capacity The number of windows the array holds; a search of more returns false (#653: every window of the native
 * cell, 10000, is returned; before, the first 1000)
 * @param count Receives the number of windows written
 * @return true if successful, false otherwise (call GetLastErrorProxy for details); the windows are then not written
 */
MODULE_API bool
FindWindowsInFieldOfViewConstraintProxy(IO::Astrodynamics::API::DTO::WindowDTO searchWindow, int observerId,
                                        int instrumentId,
                                        int targetId, const char *targetFrame, const char *targetShape,
                                        const char *aberration, double stepSize,
                                        IO::Astrodynamics::API::DTO::WindowDTO *windows, int capacity, int *count);

/**
 * Get celestial body information from its ID
 * @param bodyId ID of the celestial body
 * @return Celestial body information
 */
MODULE_API IO::Astrodynamics::API::DTO::CelestialBodyDTO GetCelestialBodyInfoProxy(int bodyId);

/**
 * Get the transformation from one frame to another at a given epoch
 * @param fromFrame Source reference frame
 * @param toFrame Target reference frame
 * @param epoch Epoch time
 * @return Frame transformation information; a NaN rotation and angular velocity, SPICE's message in GetLastErrorProxy, when
 * SPICE gives none (#714: an unknown frame, frame data that do not cover the epoch)
 */
MODULE_API IO::Astrodynamics::API::DTO::FrameTransformationDTO TransformFrameProxy(
        const char *fromFrame, const char *toFrame, double epoch);

/**
 * Get the transformations from one frame to another at the given epochs, each that of TransformFrameProxy (#966)
 * @param fromFrame Source reference frame
 * @param toFrame Target reference frame
 * @param epochs Epochs, TDB seconds past J2000
 * @param count Number of epochs
 * @param transformations Output, one per epoch
 * @return false at the first epoch SPICE fails, SPICE's message in GetLastErrorProxy, the transformations from that epoch on not
 * written; false for a negative count
 */
MODULE_API bool TransformFramesProxy(const char *fromFrame, const char *toFrame, const double *epochs, int count,
                                     IO::Astrodynamics::API::DTO::FrameTransformationDTO *transformations);

/**
 * Convert Two Line Elements (TLE) to state vector
 * @param L1 Line 1 of TLE
 * @param L2 Line 2 of TLE
 * @param L3 Line 3 of TLE
 * @param epoch Epoch time
 * @return State vector
 */
MODULE_API IO::Astrodynamics::API::DTO::StateVectorDTO ConvertTLEToStateVectorProxy(
        const char *L1, const char *L2, const char *L3, double epoch);

/**
 * Convert conic orbital elements to state vector
 * @param conicOrbitalElementsDto Conic orbital elements
 * @return State vector
 */
MODULE_API IO::Astrodynamics::API::DTO::StateVectorDTO ConvertConicElementsToStateVectorProxy(
        IO::Astrodynamics::API::DTO::ConicOrbitalElementsDTO conicOrbitalElementsDto);

/**
 * Convert equinoctial elements to state vector at epoch
 * @param equinoctialElementsDto
 * @param epoch
 * @return
 */
MODULE_API IO::Astrodynamics::API::DTO::StateVectorDTO ConvertConicElementsToStateVectorAtEpochProxy(
        IO::Astrodynamics::API::DTO::ConicOrbitalElementsDTO equinoctialElementsDto, double epoch, double gm);

/**
 * Convert state vector to conic orbital elements
 * @param stateVector State vector
 * @param mu Gravitational parameter
 * @return Conic orbital elements; NaN in every element (the epoch, centre and frame as given), SPICE's message in
 * GetLastErrorProxy, when oscltx_c fails (#714)
 */
MODULE_API IO::Astrodynamics::API::DTO::ConicOrbitalElementsDTO ConvertStateVectorToConicOrbitalElementProxy(
        IO::Astrodynamics::API::DTO::StateVectorDTO stateVector, double mu);

/**
 * Convert equinoctial elements to state vector
 * @param equinoctialElementsDto Equinoctial elements
 * @return State vector
 */
MODULE_API IO::Astrodynamics::API::DTO::StateVectorDTO ConvertEquinoctialElementsToStateVectorProxy(
        IO::Astrodynamics::API::DTO::EquinoctialElementsDTO equinoctialElementsDto);


/**
 * Propagate the state vector of a two-body system.
 * @param stateVector state vector elements of the two-body system
 * @return Propagated state vector; a NaN state at the epoch plus dt (the centre and frame as given), SPICE's message in
 * GetLastErrorProxy, when prop2b_c fails (#714)
 */
MODULE_API IO::Astrodynamics::API::DTO::StateVectorDTO Propagate2BodiesProxy(
        IO::Astrodynamics::API::DTO::StateVectorDTO stateVector, double gm, double dt);


/**
 * Get TLE elements
 * @param L1 Line 1 of TLE
 * @param L2 Line 2 of TLE
 * @param L3 Line 3 of TLE
 * @return TLE elements
 */
MODULE_API IO::Astrodynamics::API::DTO::TLEElementsDTO GetTLEElementsProxy(
        const char *L1, const char *L2, const char *L3);

/**
 * Clear kernel pool
 */
MODULE_API void KClearProxy();

/**
 * The number of kernels SPICE holds (KEEPER), every kind (#966)
 * @return the count, or -1 with SPICE's message in GetLastErrorProxy
 */
MODULE_API int KernelCountProxy();

/**
 * One entry of KEEPER, kdata_c (#966)
 * @param index Index of the entry, from 0
 * @param file Output: the file as SPICE holds its name
 * @param fileLength Capacity of file
 * @param type Output: its kind (SPK, CK, PCK, DSK, EK, TEXT, META)
 * @param typeLength Capacity of type
 * @param source Output: the meta-kernel that loaded it, empty for a file loaded by its own name
 * @param sourceLength Capacity of source
 * @return false for an index outside KEEPER
 */
MODULE_API bool KernelEntryProxy(int index, char *file, int fileLength, char *type, int typeLength, char *source,
                                 int sourceLength);

/**
 * The path of this native library as the process loaded it (#966)
 * @param path Output
 * @param length Capacity of path
 * @return false when the system does not tell it or it does not fit
 */
MODULE_API bool NativeLibraryPathProxy(char *path, int length);
#ifdef __cplusplus
}
#endif
#pragma endregion Proxy

#ifndef PROXY_H
#define PROXY_H
#define ERRORMSGLENGTH 1024

static constexpr const int lenout = 33;

/**
 * Handle error and return error message
 * @return Error message
 */
char *HandleError();

/**
 * Activate error management: SPICE returns from an error (erract_c RETURN) and prints nothing (errprt_c NONE, #727); the
 * proxies report the error through GetLastErrorProxy
 */
void ActivateErrorManagement();

#endif
