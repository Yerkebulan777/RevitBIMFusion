# LevelAssignment Algorithm

## Command flow
- Find shared parameter by GUID; generate floor models from levels.
- Compute project boundary from floor plan view outlines or crop boxes.
- For each floor: build filters, collect candidate elements, include parents.
- In a transaction, set shared parameter to the floor index on collected elements.
- Return log summary for all floors.
