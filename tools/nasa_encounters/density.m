% The expected number of collisions of NASA's Pc3D_Hall on the encounters of extract_density.py, without and with the error of the density of
% the air that the two objects share: run by hand (extract_density.py), with the CARA Analysis Tools as they are published.
% Two of its parameters are not the default ones: 1001 dates, for with 101 its sum over them is 8e-4 high (ICON: 1.60204e-4, then 1.60078e-4),
% and, under 15 m/s, the whole half orbit on each side, as for the values that NASA publishes: the dates that it takes by itself miss two of
% these three encounters, 6e-166 for 1.01e-5.
warning('off', 'all');
paths = argv();
addpath(genpath(paths{1}));
encounters = dlmread(paths{2}, ' ');
out = fopen(paths{3}, 'a');
for k = str2num(paths{4})
    radius = encounters(k, 1);
    first = encounters(k, 2:50);
    second = encounters(k, 51:99);
    alone = struct('apply_covXcorr_corrections', false, 'Neph', 1001);
    if norm(first(4:6) - second(4:6)) < 15
        alone.Tmin_initial = -Inf;
        alone.Tmax_initial = Inf;
    end
    shared = alone;
    shared.apply_covXcorr_corrections = true;
    shared.covXcorr = struct('sigp', first(43), 'Gvecp', first(44:49), 'sigs', second(43), 'Gvecs', second(44:49));
    fprintf(out, '%d', k);
    for parameters = {alone, shared}
        fprintf(out, ' %.11e', Pc3D_Hall(first(1:3), first(4:6), reshape(first(7:42), 6, 6), second(1:3), second(4:6), ...
            reshape(second(7:42), 6, 6), radius, parameters{1}));
    end
    fprintf(out, '\n');
    fflush(out);
end
