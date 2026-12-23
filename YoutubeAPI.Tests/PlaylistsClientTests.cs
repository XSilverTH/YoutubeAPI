using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;
using YoutubeAPI.Exceptions;
using YoutubeAPI.Models.Continuations;
using YoutubeAPI.Models.Enums;
using YoutubeAPI.Models.Playlists;
using YoutubeAPI.Models.Search;
using YoutubeAPI.Models.ValueTypes;

namespace YoutubeAPI.Tests;

public sealed class PlaylistsClientTests
{
    private const string SamplePlaylistId = "PLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4";
    private const string SampleVideo1 = "dQw4w9WgXcQ";
    private const string SampleVideo2 = "M7lc1UVf-VE";
    private const string SampleVideo3 = "9bZkp7q19f0";

    private static YouTubeClient CreateClient(RecordingHandler handler, bool authenticated = true)
    {
        var httpClient = new HttpClient(handler);
        var options = authenticated
            ? new YouTubeClientOptions
            {
                Authentication = YouTubeCookieAuthentication.FromNetscape(
                    ".youtube.com\tTRUE\t/\tTRUE\t2147483647\tSAPISID\ttest-sapisid\n")
            }
            : new YouTubeClientOptions();
        return new YouTubeClient(httpClient, options);
    }

    [Fact]
    public async Task GetAsyncParsesModernPageHeaderViewModelViewsMetadataAndAlerts()
    {
        var body = """
        {
          "alerts": [
            {
              "alertRenderer": {
                "type": "INFO",
                "text": { "simpleText": "3 unavailable videos are hidden" }
              }
            }
          ],
          "header": {
            "pageHeaderRenderer": {
              "pageTitle": "Lex Fridman Podcast",
              "content": {
                "pageHeaderViewModel": {
                  "title": { "dynamicTextViewModel": { "text": { "content": "Lex Fridman Podcast" } } },
                  "heroImage": {
                    "contentPreviewImageViewModel": {
                      "image": {
                        "sources": [
                          { "url": "https://i.ytimg.com/pl_c/podcast.jpg", "width": 720, "height": 720 }
                        ]
                      }
                    }
                  },
                  "description": {
                    "descriptionPreviewViewModel": {
                      "description": { "content": "Conversations about AI and science." }
                    }
                  },
                  "metadata": {
                    "contentMetadataViewModel": {
                      "metadataRows": [
                        {
                          "metadataParts": [
                            {
                              "avatarStack": {
                                "avatarStackViewModel": {
                                  "avatars": [
                                    { "avatarViewModel": { "image": { "sources": [{ "url": "https://yt3.ggpht.com/avatar.jpg", "width": 48, "height": 48 }] } } }
                                  ],
                                  "text": {
                                    "content": "Lex Fridman",
                                    "commandRuns": [
                                      {
                                        "onTap": {
                                          "innertubeCommand": {
                                            "browseEndpoint": {
                                              "browseId": "UCSHZKyawb77ixDdsGog4iWA",
                                              "canonicalBaseUrl": "/@lexfridman"
                                            }
                                          }
                                        }
                                      }
                                    ]
                                  }
                                }
                              }
                            }
                          ]
                        },
                        {
                          "metadataParts": [
                            { "text": { "content": "Podcast" } },
                            { "text": { "content": "452 episodes" } },
                            { "text": { "content": "5,095,800 views" } },
                            { "text": { "content": "Updated 2 days ago" } }
                          ]
                        }
                      ]
                    }
                  },
                  "actions": {
                    "flexibleActionsViewModel": {
                      "actionsRows": [
                        {
                          "actions": [
                            {
                              "toggleButtonViewModel": {
                                "isToggled": true,
                                "defaultButtonViewModel": {
                                  "buttonViewModel": {
                                    "iconName": "PLAYLIST_ADD",
                                    "onTap": { "innertubeCommand": { "likeEndpoint": { "status": "LIKE" } } }
                                  }
                                }
                              }
                            }
                          ]
                        }
                      ]
                    }
                  }
                }
              }
            }
          },
          "contents": {
            "twoColumnBrowseResultsRenderer": {
              "tabs": [
                {
                  "tabRenderer": {
                    "content": {
                      "sectionListRenderer": {
                        "header": {
                          "chipBarViewModel": {
                            "chips": [
                              {
                                "chipViewModel": {
                                  "text": "Creator provided",
                                  "tapCommand": {
                                    "innertubeCommand": {
                                      "showSheetCommand": {
                                        "panelLoadingStrategy": {
                                          "inlineContent": {
                                            "sheetViewModel": {
                                              "content": {
                                                "listViewModel": {
                                                  "listItems": [
                                                    {
                                                      "listItemViewModel": {
                                                        "title": { "content": "Latest" },
                                                        "rendererContext": {
                                                          "commandContext": {
                                                            "onTap": {
                                                              "innertubeCommand": {
                                                                "commandExecutorCommand": {
                                                                  "commands": [
                                                                    {
                                                                      "browseEndpoint": {
                                                                        "browseId": "VLPLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4",
                                                                        "params": "2ggECAIQAQ%3D%3D"
                                                                      }
                                                                    }
                                                                  ]
                                                                }
                                                              }
                                                            }
                                                          }
                                                        }
                                                      }
                                                    },
                                                    {
                                                      "listItemViewModel": {
                                                        "title": { "content": "Creator provided" },
                                                        "rendererContext": {
                                                          "commandContext": {
                                                            "onTap": {
                                                              "innertubeCommand": {
                                                                "browseEndpoint": {
                                                                  "browseId": "VLPLrAXtmErZgOdP_8GztsuKi9nrraNbKKp4"
                                                                }
                                                              }
                                                            }
                                                          }
                                                        }
                                                      }
                                                    }
                                                  ]
                                                }
                                              }
                                            }
                                          }
                                        }
                                      }
                                    }
                                  }
                                }
                              }
                            ]
                          }
                        }
                      }
                    }
                  }
                }
              ]
            }
          }
        }
        """;

        var viewItemsBody = """
        {
          "contents": [
            {
              "lockupViewModel": {
                "contentId": "dQw4w9WgXcQ",
                "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
                "metadata": { "lockupMetadataViewModel": { "title": { "content": "Latest Episode" } } },
                "rendererContext": {
                  "commandContext": {
                    "onTap": {
                      "innertubeCommand": {
                        "watchEndpoint": { "videoId": "dQw4w9WgXcQ", "index": 0 }
                      }
                    }
                  }
                }
              }
            }
          ]
        }
        """;

        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.Json(body),
            Response.Json(viewItemsBody));
        using var client = CreateClient(handler);

        var playlist = await client.Playlists.GetAsync(SamplePlaylistId);

        Assert.Equal(SamplePlaylistId, playlist.Id.Value);
        Assert.Equal("Lex Fridman Podcast", playlist.Title);
        Assert.Equal(PlaylistKind.Podcast, playlist.Kind);
        Assert.Equal("Conversations about AI and science.", playlist.Description);
        Assert.Equal(452, playlist.ItemCount);
        Assert.Equal(5_095_800, playlist.ViewCount);
        Assert.Equal("Updated 2 days ago", playlist.LastUpdatedText);
        Assert.Equal(3, playlist.UnavailableItemCount);
        Assert.True(playlist.IsSaved);
        Assert.Single(playlist.Thumbnails);
        Assert.NotNull(playlist.Author);
        Assert.Equal("UCSHZKyawb77ixDdsGog4iWA", playlist.Author!.Id.Value);
        Assert.Equal("Lex Fridman", playlist.Author.Title);
        Assert.Equal("@lexfridman", playlist.Author.Handle);
        Assert.Single(playlist.Author.Thumbnails);

        Assert.Equal(2, playlist.Views.Count);
        var latestView = playlist.Views[0];
        Assert.Equal("Latest", latestView.Title);
        Assert.False(latestView.IsSelected);
        Assert.True(playlist.Views[1].IsSelected);

        // Execute the bound PlaylistView without needing to know YouTube params
        var viewItems = await latestView.GetItemsPageAsync();
        Assert.Single(viewItems.Items);
        Assert.Equal("Latest Episode", viewItems.Items[0].DisplayTitle);
        Assert.Equal(1, viewItems.Items[0].Position);
        Assert.Equal(SamplePlaylistId, viewItems.Items[0].PlaylistId?.Value);

        using var reqDoc = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("VL" + SamplePlaylistId, reqDoc.RootElement.GetProperty("browseId").GetString());
        Assert.Equal("2ggECAIQAQ%3D%3D", reqDoc.RootElement.GetProperty("params").GetString());
    }

    [Fact]
    public async Task GetAsyncParsesPlaylistHeaderRendererCapabilitiesCourseKindAndUnauthenticatedSave()
    {
        var body = """
        {
          "header": {
            "playlistHeaderRenderer": {
              "playlistId": "PLZHQObOWTQDPD3MizzM2xVFitgF8hE_ab",
              "title": { "simpleText": "Essence of linear algebra" },
              "descriptionText": { "simpleText": "Visual linear algebra course." },
              "privacy": "PUBLIC",
              "isEditable": true,
              "editableDetails": { "canDelete": true },
              "numVideosText": { "runs": [{ "text": "16" }, { "text": " videos" }] },
              "viewCountText": { "simpleText": "33,800,976 views" },
              "byline": [
                { "playlistBylineRenderer": { "text": { "runs": [{ "text": "Last updated on Feb 18, 2025" }] } } }
              ],
              "playlistBadges": [
                { "metadataBadgeRenderer": { "label": "Course" } }
              ],
              "saveButton": {
                "toggleButtonRenderer": {
                  "isToggled": false,
                  "defaultNavigationEndpoint": { "modalEndpoint": {} }
                }
              },
              "ownerText": {
                "runs": [
                  {
                    "text": "3Blue1Brown",
                    "navigationEndpoint": {
                      "browseEndpoint": {
                        "browseId": "UCYO_jab_esuFRV4b17AJtAw",
                        "canonicalBaseUrl": "/@3blue1brown"
                      }
                    }
                  }
                ]
              }
            }
          },
          "contents": {
            "playlistVideoListRenderer": {
              "isEditable": true,
              "canReorder": true
            }
          }
        }
        """;

        var handler = new RecordingHandler(Response.Bootstrap, Response.Json(body));
        using var client = CreateClient(handler, authenticated: false);

        var playlist = await client.Playlists.GetAsync("PLZHQObOWTQDPD3MizzM2xVFitgF8hE_ab");

        Assert.Equal("Essence of linear algebra", playlist.Title);
        Assert.Equal("Visual linear algebra course.", playlist.Description);
        Assert.Equal(PlaylistKind.Course, playlist.Kind);
        Assert.Equal(PlaylistPrivacy.Public, playlist.Privacy);
        Assert.Equal(16, playlist.ItemCount);
        Assert.Equal(33_800_976, playlist.ViewCount);
        Assert.Equal("Last updated on Feb 18, 2025", playlist.LastUpdatedText);
        Assert.True(playlist.IsEditable);
        Assert.True(playlist.CanReorder);
        Assert.True(playlist.CanDelete);
        Assert.Null(playlist.IsSaved); // sign-in modal means unauthenticated, unknown state
        Assert.Equal("@3blue1brown", playlist.Author?.Handle);
        Assert.Equal("UCYO_jab_esuFRV4b17AJtAw", playlist.Author?.Id.Value);
    }

    [Fact]
    public async Task GetAsyncThrowsAppropriateExceptionsForNotFoundPrivateAndEmptyResponses()
    {
        var notFoundBody = """{"alerts":[{"alertRenderer":{"type":"ERROR","text":{"simpleText":"The playlist does not exist."}}}]}""";
        var privateBody = """{"alerts":[{"alertRenderer":{"type":"ERROR","text":{"simpleText":"This playlist is private."}}}]}""";
        var emptyBody = """{"responseContext":{}}""";

        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.Json(notFoundBody),
            Response.Json(privateBody),
            Response.Json(emptyBody));
        using var client = CreateClient(handler, authenticated: false);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => client.Playlists.GetAsync("PLmissing123"));
        await Assert.ThrowsAsync<ResourceUnavailableException>(() => client.Playlists.GetAsync("PLprivate123"));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => client.Playlists.GetAsync("PLempty123"));
    }

    [Fact]
    public async Task GetItemsAsyncHandlesModernLockupViewModelsContinuationItemViewModelAndRealPositions()
    {
        var page1 = """
        {
          "contents": {
            "twoColumnBrowseResultsRenderer": {
              "tabs": [
                {
                  "tabRenderer": {
                    "content": {
                      "sectionListRenderer": {
                        "contents": [
                          {
                            "itemSectionRenderer": {
                              "contents": [
                                {
                                  "lockupViewModel": {
                                    "contentId": "dQw4w9WgXcQ",
                                    "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
                                    "metadata": {
                                      "lockupMetadataViewModel": {
                                        "title": { "content": "Episode 1" },
                                        "menuButton": {
                                          "buttonViewModel": {
                                            "onTap": {
                                              "innertubeCommand": {
                                                "playlistEditEndpoint": {
                                                  "actions": [{ "setVideoId": "SET_LOCKUP_1" }]
                                                }
                                              }
                                            }
                                          }
                                        }
                                      }
                                    },
                                    "rendererContext": {
                                      "commandContext": {
                                        "onTap": {
                                          "innertubeCommand": {
                                            "watchEndpoint": { "videoId": "dQw4w9WgXcQ", "index": 0 }
                                          }
                                        }
                                      }
                                    }
                                  }
                                },
                                {
                                  "continuationItemViewModel": {
                                    "continuationCommand": {
                                      "innertubeCommand": {
                                        "clickTrackingParams": "TRACK1",
                                        "continuationCommand": { "token": "NEXT_PAGE_TOK" }
                                      }
                                    }
                                  }
                                }
                              ]
                            }
                          },
                          {
                            "continuationItemViewModel": {
                              "continuationCommand": {
                                "innertubeCommand": {
                                  "continuationCommand": { "token": "RELATED_SECTION_SHOULD_NOT_OVERWRITE" }
                                }
                              }
                            }
                          }
                        ]
                      }
                    }
                  }
                }
              ]
            }
          }
        }
        """;

        var page2 = """
        {
          "onResponseReceivedActions": [
            {
              "appendContinuationItemsAction": {
                "continuationItems": [
                  {
                    "lockupViewModel": {
                      "contentId": "M7lc1UVf-VE",
                      "contentType": "LOCKUP_CONTENT_TYPE_VIDEO",
                      "metadata": { "lockupMetadataViewModel": { "title": { "content": "Episode 101" } } },
                      "rendererContext": {
                        "commandContext": {
                          "onTap": {
                            "innertubeCommand": {
                              "watchEndpoint": { "videoId": "M7lc1UVf-VE", "index": 100 }
                            }
                          }
                        }
                      }
                    }
                  }
                ]
              }
            }
          ]
        }
        """;

        var handler = new RecordingHandler(Response.Bootstrap, Response.Json(page1), Response.Json(page2));
        using var client = CreateClient(handler, authenticated: false);

        var items = new List<PlaylistItem>();
        await foreach (var item in client.Playlists.GetItemsAsync(SamplePlaylistId))
            items.Add(item);

        Assert.Equal(2, items.Count);
        Assert.Equal(1, items[0].Position);
        Assert.Equal("SET_LOCKUP_1", items[0].Id?.Value);
        Assert.Equal(SamplePlaylistId, items[0].PlaylistId?.Value);
        Assert.Equal(101, items[1].Position);
        Assert.Equal(SampleVideo2, items[1].Video?.Id.Value);

        using var contReq = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("NEXT_PAGE_TOK", contReq.RootElement.GetProperty("continuation").GetString());
    }

    [Fact]
    public async Task MixPlaylistTransparentlyUsesNextEndpointAndPaginatesWithoutDuplicatePivot()
    {
        var mixId = PlaylistId.ForVideoMix(new VideoId(SampleVideo1));
        var mixResponse1 = """
        {
          "contents": {
            "twoColumnWatchNextResults": {
              "playlist": {
                "playlist": {
                  "title": "Mix - Rick Astley",
                  "playlistId": "RDdQw4w9WgXcQ",
                  "ownerName": { "simpleText": "YouTube" },
                  "isInfinite": true,
                  "contents": [
                    {
                      "playlistPanelVideoRenderer": {
                        "videoId": "dQw4w9WgXcQ",
                        "title": { "simpleText": "Track 1" },
                        "thumbnail": { "thumbnails": [{ "url": "https://i.ytimg.com/vi/dQw4w9WgXcQ/hqdefault.jpg", "width": 480, "height": 360 }] }
                      }
                    },
                    {
                      "playlistPanelVideoRenderer": {
                        "videoId": "M7lc1UVf-VE",
                        "title": { "simpleText": "Track 2" }
                      }
                    }
                  ]
                }
              }
            }
          }
        }
        """;

        var mixResponse2 = """
        {
          "contents": {
            "twoColumnWatchNextResults": {
              "playlist": {
                "playlist": {
                  "title": "Mix - Rick Astley",
                  "playlistId": "RDdQw4w9WgXcQ",
                  "isInfinite": true,
                  "contents": [
                    {
                      "playlistPanelVideoRenderer": {
                        "videoId": "M7lc1UVf-VE",
                        "title": { "simpleText": "Track 2" }
                      }
                    },
                    {
                      "playlistPanelVideoRenderer": {
                        "videoId": "9bZkp7q19f0",
                        "title": { "simpleText": "Track 3" }
                      }
                    }
                  ]
                }
              }
            }
          }
        }
        """;

        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.Json(mixResponse1),
            Response.Json(mixResponse1),
            Response.Json(mixResponse2));
        using var client = CreateClient(handler, authenticated: false);

        var playlist = await client.Playlists.GetAsync(mixId);
        Assert.Equal(PlaylistKind.Mix, playlist.Kind);
        Assert.True(playlist.IsInfinite);
        Assert.Equal("Mix - Rick Astley", playlist.Title);
        Assert.Equal("YouTube", playlist.Author?.Title);
        Assert.Single(playlist.Thumbnails);
        Assert.Contains("/next", handler.Requests[1].Uri, StringComparison.Ordinal);

        var page1 = await client.Playlists.GetItemsPageAsync(mixId);
        Assert.Equal(2, page1.Items.Count);
        Assert.Equal(1, page1.Items[0].Position);
        Assert.Equal(2, page1.Items[1].Position);
        Assert.NotNull(page1.Next);

        // Round-trip Mix continuation through Export/Import
        var restored = PlaylistItemsContinuation.Import(page1.Next!.Export());
        var page2 = await client.Playlists.GetItemsPageAsync(restored);
        Assert.Single(page2.Items); // pivot Track 2 deduplicated
        Assert.Equal(SampleVideo3, page2.Items[0].Video?.Id.Value);
        Assert.Equal(3, page2.Items[0].Position);

        using var nextBody = JsonDocument.Parse(handler.Requests[3].Body);
        Assert.Equal("RDdQw4w9WgXcQ", nextBody.RootElement.GetProperty("playlistId").GetString());
        Assert.Equal(SampleVideo2, nextBody.RootElement.GetProperty("videoId").GetString());
    }

    [Fact]
    public async Task CreateWithSourcePlaylistAndUpdateAndBatchEditSendExpectedActions()
    {
        var addResultBody = """
        {
          "status": "STATUS_SUCCEEDED",
          "playlistEditResults": [
            {
              "playlistEditVideoAddedResultData": {
                "videoId": "dQw4w9WgXcQ",
                "setVideoId": "NEW_SET_1"
              }
            }
          ]
        }
        """;

        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.Json("""{"playlistId":"PLcloned999"}"""),
            Response.Json("""{"status":"STATUS_SUCCEEDED"}"""),
            Response.Json(addResultBody));
        using var client = CreateClient(handler);

        var createdId = await client.Playlists.CreateAsync(new CreatePlaylistRequest("Cloned", "From source", PlaylistPrivacy.Unlisted)
        {
            SourcePlaylist = PlaylistId.Parse(SamplePlaylistId)
        });
        Assert.Equal("PLcloned999", createdId.Value);

        using (var createReq = JsonDocument.Parse(handler.Requests[1].Body))
            Assert.Equal(SamplePlaylistId, createReq.RootElement.GetProperty("sourcePlaylistId").GetString());

        await client.Playlists.UpdateAsync(createdId, title: "Renamed", description: "New desc", privacy: PlaylistPrivacy.Public);
        using (var updateReq = JsonDocument.Parse(handler.Requests[2].Body))
        {
            var actions = updateReq.RootElement.GetProperty("actions").EnumerateArray().ToArray();
            Assert.Equal(3, actions.Length);
            Assert.Equal("ACTION_SET_PLAYLIST_NAME", actions[0].GetProperty("action").GetString());
            Assert.Equal("Renamed", actions[0].GetProperty("playlistName").GetString());
            Assert.Equal("ACTION_SET_PLAYLIST_DESCRIPTION", actions[1].GetProperty("action").GetString());
            Assert.Equal("New desc", actions[1].GetProperty("playlistDescription").GetString());
            Assert.Equal("ACTION_SET_PLAYLIST_PRIVACY", actions[2].GetProperty("action").GetString());
            Assert.Equal("PUBLIC", actions[2].GetProperty("playlistPrivacy").GetString());
        }

        var added = await client.Playlists.EditAsync(createdId, edit => edit
            .AddVideo(SampleVideo1, allowDuplicates: false)
            .AddPlaylist(SamplePlaylistId)
            .RemoveVideo(SampleVideo2)
            .MoveItemBefore(new PlaylistItemId("SET_B"), new PlaylistItemId("SET_A")));

        Assert.Single(added);
        Assert.Equal(SampleVideo1, added[0].VideoId.Value);
        Assert.Equal("NEW_SET_1", added[0].ItemId?.Value);

        using (var batchReq = JsonDocument.Parse(handler.Requests[3].Body))
        {
            var actions = batchReq.RootElement.GetProperty("actions").EnumerateArray().ToArray();
            Assert.Equal(4, actions.Length);
            Assert.Equal("ACTION_ADD_VIDEO", actions[0].GetProperty("action").GetString());
            Assert.Equal("DEDUPE_OPTION_CHECK", actions[0].GetProperty("dedupeOption").GetString());
            Assert.Equal("ACTION_ADD_PLAYLIST", actions[1].GetProperty("action").GetString());
            Assert.Equal(SamplePlaylistId, actions[1].GetProperty("addedFullListId").GetString());
            Assert.Equal("ACTION_REMOVE_VIDEO_BY_VIDEO_ID", actions[2].GetProperty("action").GetString());
            Assert.Equal(SampleVideo2, actions[2].GetProperty("removedVideoId").GetString());
            Assert.Equal("ACTION_MOVE_VIDEO_BEFORE", actions[3].GetProperty("action").GetString());
            Assert.Equal("SET_B", actions[3].GetProperty("setVideoId").GetString());
            Assert.Equal("SET_A", actions[3].GetProperty("movedSetVideoIdSuccessor").GetString());
        }
    }

    [Fact]
    public async Task ReorderingHelpersResolveNeighborsForTopBottomAndNumericPosition()
    {
        var itemsBody = """
        {
          "contents": [
            {"playlistVideoRenderer":{"videoId":"dQw4w9WgXcQ","title":{"simpleText":"One"},"setVideoId":"SET_1","isPlayable":true,"index":{"simpleText":"1"}}},
            {"playlistVideoRenderer":{"videoId":"M7lc1UVf-VE","title":{"simpleText":"Two"},"setVideoId":"SET_2","isPlayable":true,"index":{"simpleText":"2"}}},
            {"playlistVideoRenderer":{"videoId":"9bZkp7q19f0","title":{"simpleText":"Three"},"setVideoId":"SET_3","isPlayable":true,"index":{"simpleText":"3"}}}
          ]
        }
        """;

        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.Json(itemsBody), // MoveToTop reads page
            Response.Json("""{"status":"STATUS_SUCCEEDED"}"""), // MoveBefore SET_1
            Response.Json(itemsBody), // MoveToBottom reads page
            Response.Json("""{"status":"STATUS_SUCCEEDED"}"""), // MoveAfter SET_3
            Response.Json(itemsBody), // MoveItemAsync(SET_1 -> pos 2) reads page
            Response.Json("""{"status":"STATUS_SUCCEEDED"}""")); // MoveBefore SET_3 (between SET_2 and SET_3)
        using var client = CreateClient(handler);

        await client.Playlists.MoveItemToTopAsync("PL12345", new PlaylistItemId("SET_3"));
        using (var req = JsonDocument.Parse(handler.Requests[2].Body))
        {
            var action = req.RootElement.GetProperty("actions")[0];
            Assert.Equal("ACTION_MOVE_VIDEO_BEFORE", action.GetProperty("action").GetString());
            Assert.Equal("SET_3", action.GetProperty("setVideoId").GetString());
            Assert.Equal("SET_1", action.GetProperty("movedSetVideoIdSuccessor").GetString());
        }

        await client.Playlists.MoveItemToBottomAsync("PL12345", new PlaylistItemId("SET_1"));
        using (var req = JsonDocument.Parse(handler.Requests[4].Body))
        {
            var action = req.RootElement.GetProperty("actions")[0];
            Assert.Equal("ACTION_MOVE_VIDEO_AFTER", action.GetProperty("action").GetString());
            Assert.Equal("SET_1", action.GetProperty("setVideoId").GetString());
            Assert.Equal("SET_3", action.GetProperty("movedSetVideoIdPredecessor").GetString());
        }

        await client.Playlists.MoveItemAsync("PL12345", new PlaylistItemId("SET_1"), targetPosition: 2);
        using (var req = JsonDocument.Parse(handler.Requests[6].Body))
        {
            var action = req.RootElement.GetProperty("actions")[0];
            Assert.Equal("ACTION_MOVE_VIDEO_BEFORE", action.GetProperty("action").GetString());
            Assert.Equal("SET_1", action.GetProperty("setVideoId").GetString());
            Assert.Equal("SET_3", action.GetProperty("movedSetVideoIdSuccessor").GetString());
        }
    }

    [Fact]
    public async Task SaveUnsaveMembershipsWatchLaterAndBoundModelMethodsWorkSeamlessly()
    {
        var membershipsBody = """
        {
          "contents": [
            {
              "addToPlaylistRenderer": {
                "playlists": [
                  {
                    "playlistAddToOptionRenderer": {
                      "playlistId": "WL",
                      "title": { "simpleText": "Watch later" },
                      "privacyIcon": { "iconType": "PRIVACY_PRIVATE" },
                      "containsSelectedVideos": "ALL"
                    }
                  },
                  {
                    "playlistAddToOptionRenderer": {
                      "playlistId": "PLfav123",
                      "title": { "simpleText": "Favorites" },
                      "privacyIcon": { "iconType": "PRIVACY_PUBLIC" },
                      "containsSelectedVideos": "NONE"
                    }
                  }
                ]
              }
            }
          ]
        }
        """;

        var itemsBody = """
        {
          "contents": [
            {"playlistVideoRenderer":{"videoId":"dQw4w9WgXcQ","title":{"simpleText":"Unavailable"},"setVideoId":"SET_UNAVAIL","isPlayable":false}}
          ]
        }
        """;

        var handler = new RecordingHandler(
            Response.Bootstrap,
            Response.Json("""{"responseContext":{}}"""), // Save
            Response.Json("""{"responseContext":{}}"""), // Unsave
            Response.Json(membershipsBody),              // GetMemberships
            Response.Json("""{"status":"STATUS_SUCCEEDED"}"""), // membership.AddVideoAsync
            Response.Json("""{"status":"STATUS_SUCCEEDED"}"""), // AddToWatchLater
            Response.Json("""{"status":"STATUS_SUCCEEDED"}"""), // RemoveFromWatchLater
            Response.Json(itemsBody),                    // GetItemsPage
            Response.Json("""{"status":"STATUS_SUCCEEDED"}""")); // item.RemoveAsync
        using var client = CreateClient(handler);

        await client.Playlists.SaveAsync(SamplePlaylistId);
        Assert.Contains("like/like", handler.Requests[1].Uri, StringComparison.Ordinal);
        using (var saveReq = JsonDocument.Parse(handler.Requests[1].Body))
            Assert.Equal(SamplePlaylistId, saveReq.RootElement.GetProperty("target").GetProperty("playlistId").GetString());

        await client.Playlists.UnsaveAsync(SamplePlaylistId);
        Assert.Contains("like/removelike", handler.Requests[2].Uri, StringComparison.Ordinal);

        var memberships = await client.Playlists.GetMembershipsAsync(SampleVideo1);
        Assert.Equal(2, memberships.Count);
        Assert.Equal("WL", memberships[0].PlaylistId.Value);
        Assert.Equal(PlaylistPrivacy.Private, memberships[0].Privacy);
        Assert.Equal(PlaylistMembershipStatus.All, memberships[0].Status);
        Assert.True(memberships[0].ContainsAll);
        Assert.Equal(PlaylistMembershipStatus.None, memberships[1].Status);
        Assert.False(memberships[1].ContainsAny);

        // Bound membership action
        await memberships[1].AddVideoAsync(SampleVideo1);
        using (var addReq = JsonDocument.Parse(handler.Requests[4].Body))
            Assert.Equal("PLfav123", addReq.RootElement.GetProperty("playlistId").GetString());

        // Watch Later helpers
        await client.Playlists.AddToWatchLaterAsync(SampleVideo1);
        using (var wlAdd = JsonDocument.Parse(handler.Requests[5].Body))
            Assert.Equal("WL", wlAdd.RootElement.GetProperty("playlistId").GetString());

        await client.Playlists.RemoveFromWatchLaterAsync(SampleVideo1);
        using (var wlRem = JsonDocument.Parse(handler.Requests[6].Body))
        {
            Assert.Equal("WL", wlRem.RootElement.GetProperty("playlistId").GetString());
            Assert.Equal("ACTION_REMOVE_VIDEO_BY_VIDEO_ID", wlRem.RootElement.GetProperty("actions")[0].GetProperty("action").GetString());
        }

        // Bound PlaylistItem removal & explicit isPlayable=false respect
        var page = await client.Playlists.GetItemsPageAsync("PLfav123");
        var item = Assert.Single(page.Items);
        Assert.False(item.IsAvailable);
        Assert.Equal("Unavailable", item.UnavailableReason);
        await item.RemoveAsync();
        using (var remReq = JsonDocument.Parse(handler.Requests[8].Body))
        {
            Assert.Equal("PLfav123", remReq.RootElement.GetProperty("playlistId").GetString());
            Assert.Equal("SET_UNAVAIL", remReq.RootElement.GetProperty("actions")[0].GetProperty("setVideoId").GetString());
        }
    }

    [Fact]
    public async Task WatchLaterAndLikedVideosRequireAuthenticationAndDetachedModelsThrow()
    {
        var handler = new RecordingHandler(Response.Bootstrap);
        using var client = CreateClient(handler, authenticated: false);

        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Playlists.GetWatchLaterAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Playlists.GetLikedVideosAsync());
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Playlists.SaveAsync(SamplePlaylistId));
        await Assert.ThrowsAsync<AuthenticationRequiredException>(() => client.Playlists.GetMembershipsAsync(SampleVideo1));

        var detachedItem = new PlaylistItem(new PlaylistItemId("SET_1"), 1, null, "Title", false)
        {
            PlaylistId = PlaylistId.Parse(SamplePlaylistId)
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => detachedItem.RemoveAsync());
    }

    [Fact]
    public async Task SearchLockupViewModelExtractsPlaylistThumbnailsItemCountAuthorHandleAndKind()
    {
        var searchBody = """
        {
          "contents": {
            "twoColumnSearchResultsRenderer": {
              "primaryContents": {
                "sectionListRenderer": {
                  "contents": [
                    {
                      "itemSectionRenderer": {
                        "contents": [
                          {
                            "lockupViewModel": {
                              "contentId": "PLZHQObOWTQDPD3MizzM2xVFitgF8hE_ab",
                              "contentType": "LOCKUP_CONTENT_TYPE_PLAYLIST",
                              "contentImage": {
                                "collectionThumbnailViewModel": {
                                  "primaryThumbnail": {
                                    "thumbnailViewModel": {
                                      "image": {
                                        "sources": [
                                          { "url": "https://i9.ytimg.com/s_p/course.jpg", "width": 800, "height": 450 }
                                        ]
                                      },
                                      "overlays": [
                                        {
                                          "thumbnailOverlayBadgeViewModel": {
                                            "thumbnailBadges": [
                                              { "thumbnailBadgeViewModel": { "text": "16 lessons" } }
                                            ]
                                          }
                                        }
                                      ]
                                    }
                                  }
                                }
                              },
                              "metadata": {
                                "lockupMetadataViewModel": {
                                  "title": { "content": "Essence of linear algebra" },
                                  "metadata": {
                                    "contentMetadataViewModel": {
                                      "metadataRows": [
                                        {
                                          "metadataParts": [
                                            {
                                              "text": {
                                                "content": "3Blue1Brown",
                                                "commandRuns": [
                                                  {
                                                    "onTap": {
                                                      "innertubeCommand": {
                                                        "browseEndpoint": {
                                                          "browseId": "UCYO_jab_esuFRV4b17AJtAw",
                                                          "canonicalBaseUrl": "/@3blue1brown"
                                                        }
                                                      }
                                                    }
                                                  }
                                                ]
                                              }
                                            },
                                            { "text": { "content": "Course" } }
                                          ]
                                        },
                                        {
                                          "metadataParts": [
                                            { "text": { "content": "Updated today" } }
                                          ]
                                        }
                                      ]
                                    }
                                  }
                                }
                              }
                            }
                          }
                        ]
                      }
                    }
                  ]
                }
              }
            }
          }
        }
        """;

        var handler = new RecordingHandler(Response.Bootstrap, Response.Json(searchBody));
        using var client = CreateClient(handler, authenticated: false);

        var page = await client.Search.GetPageAsync("linear algebra", SearchKind.Playlist);
        var result = Assert.IsType<PlaylistSearchResult>(Assert.Single(page.Items));
        var summary = result.Playlist;

        Assert.Equal("PLZHQObOWTQDPD3MizzM2xVFitgF8hE_ab", summary.Id.Value);
        Assert.Equal("Essence of linear algebra", summary.Title);
        Assert.Equal(16, summary.ItemCount);
        Assert.Equal(PlaylistKind.Course, summary.Kind);
        Assert.Equal("Updated today", summary.LastUpdatedText);
        Assert.Single(summary.Thumbnails);
        Assert.NotNull(summary.Author);
        Assert.Equal("UCYO_jab_esuFRV4b17AJtAw", summary.Author!.Id.Value);
        Assert.Equal("3Blue1Brown", summary.Author.Title);
        Assert.Equal("@3blue1brown", summary.Author.Handle);
    }

    private sealed class RecordingHandler(params Response[] responses) : HttpMessageHandler
    {
        private readonly Queue<Response> _responses = new(responses);
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!.ToString(), body));
            var next = _responses.Dequeue();
            next.Message.RequestMessage = request;
            return next.Message;
        }
    }

    private sealed record RecordedRequest(HttpMethod Method, string Uri, string Body);

    private sealed record Response(HttpResponseMessage Message)
    {
        public static Response Bootstrap => new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "<html>\"INNERTUBE_API_KEY\":\"test-key\",\"INNERTUBE_CONTEXT_CLIENT_VERSION\":\"2.20260828.01.00\"</html>",
                Encoding.UTF8, "text/html")
        });

        public static Response Json(string json) => new(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
    }
}
