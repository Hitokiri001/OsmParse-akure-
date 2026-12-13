"""Grid geometry helpers used by the OSM tile splitter."""

import math


def _is_grid_boundary(value, tile_size):
    grid_coordinate = value / tile_size
    return math.isclose(
        grid_coordinate,
        round(grid_coordinate),
        rel_tol=0.0,
        abs_tol=1e-10,
    )


def _segment_intersects_cell(a, b, min_x, min_y, max_x, max_y):
    dx = b[0] - a[0]
    dy = b[1] - a[1]
    t_min = 0.0
    t_max = 1.0

    for p, q in (
        (-dx, a[0] - min_x),
        (dx, max_x - a[0]),
        (-dy, a[1] - min_y),
        (dy, max_y - a[1]),
    ):
        if p == 0:
            if q < 0:
                return False
            continue

        t = q / p
        if p < 0:
            if t > t_max:
                return False
            t_min = max(t_min, t)
        else:
            if t < t_min:
                return False
            t_max = min(t_max, t)

    # Endpoint-only contact does not put any road length inside the cell.
    return t_max - t_min > 1e-12


def segment_tiles(a, b, tile_size):
    """Return all grid cells traversed by a non-degenerate world-space segment.

    Coordinates use the same planar meter space as the chunk grid. Grid edges
    are treated as closed so a segment running along an edge is assigned to
    both neighboring cells; endpoint-only contact is excluded.
    """
    if tile_size <= 0:
        raise ValueError("tile_size must be positive")

    if a == b:
        return set()

    min_x = min(a[0], b[0])
    max_x = max(a[0], b[0])
    min_y = min(a[1], b[1])
    max_y = max(a[1], b[1])

    first_x = math.floor(min_x / tile_size)
    if _is_grid_boundary(min_x, tile_size):
        first_x -= 1
    last_x = math.floor(max_x / tile_size)

    first_y = math.floor(min_y / tile_size)
    if _is_grid_boundary(min_y, tile_size):
        first_y -= 1
    last_y = math.floor(max_y / tile_size)

    result = set()
    for tile_x in range(first_x, last_x + 1):
        for tile_y in range(first_y, last_y + 1):
            cell_min_x = tile_x * tile_size
            cell_min_y = tile_y * tile_size
            if _segment_intersects_cell(
                a,
                b,
                cell_min_x,
                cell_min_y,
                cell_min_x + tile_size,
                cell_min_y + tile_size,
            ):
                result.add((tile_x, tile_y))

    return result
