# Keep DimensionFacePick / DimensionLineOverhang as separate modules

Architecture review suggested folding these tiny pure extracts into `PlanLineDimensioner`. We keep the split: net8 tests already hit FacePick/Overhang, real “few refs” bugs live in how Dimensioner builds picks (view range, along filter), and ROI of a fold is low. Future reviews should not re-propose the fold without new evidence.
