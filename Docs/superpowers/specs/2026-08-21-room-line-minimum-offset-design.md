# Minimum offset for merged room lines

## Scope

The rule applies only to the cross-room merge at pipeline step 6. Local merge at step 3 remains unchanged because its lines have not received their standard inward offset yet.

## Behaviour

The merge still starts with the existing material-length-weighted midpoint. For every source boundary in the merged groups, the result measures its inward distance from that boundary. The required minimum is half of the standard room offset calculated for that boundary's room, length, and inward placement. If the midpoint violates one or more minima, it moves inward to the greatest required position. A midpoint that satisfies every minimum is unchanged.

## Verification

Pure geometry tests cover both outcomes: moving an invalid midpoint to the greatest requirement and retaining a valid midpoint. Existing room-pipeline tests and the module build verify the integration.
