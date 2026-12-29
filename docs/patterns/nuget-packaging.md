# NuGet Packaging

This page describes notes on how projects within this template could be split into separate NuGet packages for
standardization. This template is not made to publish NuGet packages beyond the Interop project (and even that is left
as an exercise for the adopting developer) and has no plans to publish further package. Making a downstream fork of this
repository that instead relies on in-house NuGet packages carved off of the template is an exercise for the adaptor.

## Carving API Projects

The main point of a NuGet package is to standardize and distribute logic as a library.

This Job Worker template already:

* Partitions code off into subprojects
* Shares some projects 1-to-1 with its Job Worker example sibling
  at [RedShirt.Example.JobWorker](https://github.com/adeutscher/RedShirt.Example.JobWorker) (different namespaces aside)
* Lays groundwork so that ideally a developer never has to touch certain projects after running the initialization
  script

If you are using these templates multiple times over as part of a larger effort it makes sense to consider standardizing
that logic across instances.

This template's main reasoning for not using separate NuGet packages is convenience, transparency, and development
convenience with one repo. That thinking doesn't necessarily hold up in an applied project that might not need to be
transparent with the public and might involve keeping multiple repos up to standard.

### Pros and Cons

Pros of carving off logic:

* Direct API codebase is smaller.
* Easy to keep multiple APIs up to standard and prevents drift.

Cons of carving off logic:

* Need to also have a repository set up to publish NuGets to.
* Extra development steps of updating a library repository and publishing a NuGet.
* Potentially introducing package conflicts. I've particularly noticed this when dealing with AWSSDK projects, which
  have a secondary dependency on `AWSSDK.Core`. For example, using a NuGet with implementation shortcuts for S3 for a
  project that already used other AWS elements made partitioning more trouble than it was worth because of `AWSSDK.Core`
  upgrade conflicts.

### NuGet Candidates

If you wanted to carve off logic into NuGets, then I would suggest:

* Common projects
    * Such as:
        * `Common.Distributed` (Redis)
        * Secret Managers
        * HTTP connectors (at the very least `Connectors.Common.Http`)
    * Many of these projects are also used by
      the [JobWorker template](https://github.com/adeutscher/RedShirt.Example.JobWorker).

### Conclusion

At the end of the day, you'll need to weigh the standardization potential of packaging versus the speed of just
copy-pasting common code (especially if the common code is well-abstracted and partitioned off already).