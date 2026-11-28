extends Node

func OnLoad(_game, bridge):
    bridge.gameplay_hook("research.draw_price", "after", _discount, 0)

func _discount(_point, _args, price):
    return int(price / 2.0)
