extends Node
func OnMultiplayerLoad(api):
    api.register_channel("approval", 1)
